import AppKit
import CoreImage.CIFilterBuiltins
import Network
import NotchBarCore

/// A tiny web server that hands one file to a phone on the same Wi-Fi.
final class PhoneServer: @unchecked Sendable {
    private let file: URL
    private let size: UInt64
    private let token = UUID().uuidString.replacingOccurrences(of: "-", with: "").prefix(12).lowercased()
    private let queue = DispatchQueue(label: "notchbar.phone")
    private let listener: NWListener

    init(file: URL) throws {
        self.file = file
        size = UInt64((try file.resourceValues(forKeys: [.fileSizeKey])).fileSize ?? 0)
        listener = try NWListener(using: .tcp)
    }

    func start(_ ready: @escaping @Sendable (String?) -> Void) {
        listener.stateUpdateHandler = { [weak self] state in
            guard let self else { return }
            switch state {
            case .ready:
                guard let port = self.listener.port, let address = PhoneServer.address() else { ready(nil); return }
                ready("http://\(address):\(port.rawValue)/\(self.token)")
            case .failed: ready(nil)
            default: break
            }
        }
        listener.newConnectionHandler = { [weak self] connection in
            guard let self else { return }
            connection.start(queue: self.queue)
            self.read(connection, Data())
        }
        listener.start(queue: queue)
    }

    func stop() { listener.cancel() }

    private func read(_ c: NWConnection, _ sofar: Data) {
        c.receive(minimumIncompleteLength: 1, maximumLength: 16_384) { [weak self] data, _, ended, error in
            guard let self, let data, error == nil else { c.cancel(); return }
            let all = sofar + data
            if let end = all.range(of: Data("\r\n\r\n".utf8)) {
                self.answer(c, String(decoding: all[..<end.lowerBound], as: UTF8.self))
            } else if ended || all.count > 32_768 {
                c.cancel()
            } else {
                self.read(c, all)
            }
        }
    }

    private func answer(_ c: NWConnection, _ head: String) {
        guard let request = HTTP.parse(head), ["GET", "HEAD"].contains(request.method) else { return say(c, "405 Method Not Allowed", "Not allowed") }
        let name = file.lastPathComponent
        if request.path == "/\(token)" {
            let title = HTTP.escape(name)
            let amount = ByteCountFormatter.string(fromByteCount: Int64(size), countStyle: .file)
            say(c, "200 OK", """
            <!doctype html><meta name=viewport content="width=device-width,initial-scale=1"><title>\(title)</title>
            <body style="margin:0;background:#111;color:#fff;font:17px system-ui;display:grid;place-items:center;height:100vh;text-align:center">
            <div style="padding:24px;overflow-wrap:anywhere"><h2>\(title)</h2><p style="color:#aaa">\(amount)</p>
            <a href="/\(token)/file" style="display:inline-block;padding:16px 36px;border-radius:99px;background:#fff;color:#111;text-decoration:none;font-weight:600">Download</a></div>
            """)
            return
        }
        guard request.path == "/\(token)/file", let handle = try? FileHandle(forReadingFrom: file) else { return say(c, "404 Not Found", "Not found") }
        var from: UInt64 = 0, count = size, status = "200 OK", extra = ""
        switch HTTP.slice(request.range, size: size) {
        case .whole: break
        case .impossible:
            try? handle.close()
            return say(c, "416 Range Not Satisfiable", "", "Content-Range: bytes */\(size)\r\n")
        case .part(let a, let b):
            from = a
            count = b - a + 1
            status = "206 Partial Content"
            extra = "Content-Range: bytes \(a)-\(b)/\(size)\r\n"
        }
        let head = "HTTP/1.1 \(status)\r\nContent-Type: \(HTTP.mime(name))\r\nContent-Length: \(count)\r\nAccept-Ranges: bytes\r\n\(extra)"
            + "Content-Disposition: attachment; filename*=UTF-8''\(HTTP.headerName(name))\r\nConnection: close\r\n\r\n"
        if request.method == "HEAD" {
            try? handle.close()
            return finish(c, Data(head.utf8))
        }
        try? handle.seek(toOffset: from)
        let left = count
        c.send(content: Data(head.utf8), completion: .contentProcessed { [weak self] error in
            if error == nil { self?.pump(c, handle, left) } else { try? handle.close(); c.cancel() }
        })
    }

    private func pump(_ c: NWConnection, _ handle: FileHandle, _ left: UInt64) {
        guard left > 0, let data = try? handle.read(upToCount: Int(min(left, 524_288))), !data.isEmpty else {
            try? handle.close()
            return finish(c, nil)
        }
        c.send(content: data, completion: .contentProcessed { [weak self] error in
            if error == nil { self?.pump(c, handle, left - UInt64(data.count)) } else { try? handle.close(); c.cancel() }
        })
    }

    private func say(_ c: NWConnection, _ status: String, _ body: String, _ extra: String = "") {
        let data = Data(body.utf8)
        finish(c, Data("HTTP/1.1 \(status)\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: \(data.count)\r\n\(extra)Connection: close\r\n\r\n".utf8) + data)
    }

    private func finish(_ c: NWConnection, _ data: Data?) {
        c.send(content: data, contentContext: .finalMessage, isComplete: true, completion: .contentProcessed { _ in c.cancel() })
    }

    /// This Mac's address on Wi-Fi or a cable.
    static func address() -> String? {
        var first: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&first) == 0 else { return nil }
        defer { freeifaddrs(first) }
        var found: [(name: String, address: String)] = []
        var next = first
        while let item = next {
            next = item.pointee.ifa_next
            guard let address = item.pointee.ifa_addr, address.pointee.sa_family == UInt8(AF_INET),
                  Int32(item.pointee.ifa_flags) & IFF_UP != 0 else { continue }
            let name = String(cString: item.pointee.ifa_name)
            guard name.hasPrefix("en") else { continue }
            var text = [CChar](repeating: 0, count: Int(NI_MAXHOST))
            guard getnameinfo(address, socklen_t(address.pointee.sa_len), &text, socklen_t(text.count), nil, 0, NI_NUMERICHOST) == 0 else { continue }
            let value = String(cString: text)
            if !value.hasPrefix("169.254.") { found.append((name, value)) }
        }
        return found.sorted { $0.name < $1.name }.first?.address
    }

    static func qr(_ text: String) -> NSImage? {
        let filter = CIFilter.qrCodeGenerator()
        filter.message = Data(text.utf8)
        filter.correctionLevel = "M"
        guard let code = filter.outputImage?.transformed(by: CGAffineTransform(scaleX: 8, y: 8)),
              let picture = CIContext().createCGImage(code, from: code.extent) else { return nil }
        return NSImage(cgImage: picture, size: code.extent.size)
    }
}

/// Files parked on the notch, and the one being sent to a phone.
@MainActor
final class Shelf: ObservableObject {
    static let shared = Shelf()
    @Published var files: [URL] = Keep.load("shelf", [URL]()).filter { FileManager.default.fileExists(atPath: $0.path) }
    @Published var sending: URL?
    @Published var code: NSImage?
    @Published var link = ""
    @Published var problem = ""
    private var server: PhoneServer?

    func add(_ new: [URL]) {
        for url in new where !files.contains(url) { files.insert(url, at: 0) }
        Keep.save("shelf", files)
    }

    func remove(_ url: URL) {
        files.removeAll { $0 == url }
        Keep.save("shelf", files)
    }

    func clear() {
        files = []
        Keep.save("shelf", files)
    }

    func airDrop(_ urls: [URL]) {
        guard !urls.isEmpty, let service = NSSharingService(named: .sendViaAirDrop), service.canPerform(withItems: urls) else {
            NotchWindow.shared.say("AirDrop is not available")
            return
        }
        NSApplication.shared.activate(ignoringOtherApps: true)
        service.perform(withItems: urls)
    }

    func choose(_ then: @escaping @MainActor (URL) -> Void) {
        NotchWindow.shared.close()
        let panel = NSOpenPanel()
        panel.canChooseDirectories = false
        NSApplication.shared.activate(ignoringOtherApps: true)
        if panel.runModal() == .OK, let url = panel.url {
            then(url)
            NotchWindow.shared.show(.files)
        }
    }

    func send(_ url: URL) {
        stopSending()
        sending = url
        guard !url.hasDirectoryPath else { problem = "Folders cannot be sent. Compress it first."; return }
        do {
            let server = try PhoneServer(file: url)
            self.server = server
            server.start { address in
                Task { @MainActor in
                    let me = Shelf.shared
                    guard me.sending == url else { return }
                    guard let address else { me.problem = "Connect this Mac to Wi-Fi first."; return }
                    me.link = address
                    me.code = PhoneServer.qr(address)
                }
            }
        } catch { problem = "Could not open this file." }
    }

    func stopSending() {
        server?.stop()
        server = nil
        sending = nil
        code = nil
        link = ""
        problem = ""
    }
}
