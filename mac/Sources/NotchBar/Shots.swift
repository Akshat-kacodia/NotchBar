import AppKit
import Vision

/// Copies every new screenshot to the clipboard. The file stays where the Mac saved it.
@MainActor
final class Shots: ObservableObject {
    static let shared = Shots()
    @Published var on = Keep.load("shotsOn", true) { didSet { Keep.save("shotsOn", on); watch() } }
    @Published var denied = false
    @Published private(set) var preview = true      // the picture that floats in the corner first
    private(set) var wantsText = false
    private var textNumber = 0
    private var source: DispatchSourceFileSystemObject?
    private var folder: URL?
    private var seen: Set<String> = []

    func start() {
        watch()
        // The save folder can be changed in the Mac's own Screenshot options.
        every(20) { [weak self] in
            guard let self else { return }
            self.readPreview()
            if self.denied || (self.source != nil && self.folder != Shots.saveFolder()) { self.watch() }
        }
    }

    private static func setting(_ key: String) -> Any? {
        let domain = "com.apple.screencapture" as CFString
        CFPreferencesAppSynchronize(domain)
        return CFPreferencesCopyAppValue(key as CFString, domain)
    }

    private static func saveFolder() -> URL {
        if let path = setting("location") as? String, !path.isEmpty {
            let full = (path as NSString).expandingTildeInPath
            var isFolder: ObjCBool = false
            if FileManager.default.fileExists(atPath: full, isDirectory: &isFolder), isFolder.boolValue { return URL(fileURLWithPath: full) }
        }
        return FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Desktop")
    }

    private func readPreview() {
        let value = (Shots.setting("show-thumbnail") as? Bool) ?? true
        if value != preview { preview = value }
    }

    /// Without the floating picture the file, and so the copy, arrives at once.
    func setPreview(_ show: Bool) {
        let domain = "com.apple.screencapture" as CFString
        CFPreferencesSetAppValue("show-thumbnail" as CFString, NSNumber(value: show), domain)
        CFPreferencesAppSynchronize(domain)
        preview = show
    }

    private func watch() {
        source?.cancel()
        source = nil
        readPreview()
        guard on || wantsText else { return }
        let place = Shots.saveFolder()
        folder = place
        // The first look makes the Mac ask for access to the folder. It may wait for an answer, so not on the main thread.
        Task {
            let names = await Task.detached { try? FileManager.default.contentsOfDirectory(atPath: place.path) }.value
            guard folder == place, source == nil, on || wantsText else { return }
            guard let names else { denied = true; return }
            denied = false
            seen = Set(names)
            let fd = Darwin.open(place.path, O_EVTONLY)
            guard fd >= 0 else { denied = true; return }
            let s = DispatchSource.makeFileSystemObjectSource(fileDescriptor: fd, eventMask: .write, queue: .main)
            s.setEventHandler { MainActor.assumeIsolated { Shots.shared.look() } }
            s.setCancelHandler { Darwin.close(fd) }
            s.resume()
            source = s
        }
    }

    private func look() {
        guard let folder, let list = try? FileManager.default.contentsOfDirectory(atPath: folder.path) else { return }
        let names = Set(list)
        let fresh = names.subtracting(seen)
        seen = names
        for name in fresh where !name.hasPrefix(".") {
            let file = folder.appendingPathComponent(name)
            guard ["png", "jpg", "jpeg", "heic", "tiff"].contains(file.pathExtension.lowercased()) else { continue }
            Task { await take(file) }
        }
    }

    /// The Mac marks its own screenshots, whatever they are called and in any language.
    private static func isShot(_ file: URL) -> Bool {
        guard getxattr(file.path, "com.apple.metadata:kMDItemIsScreenCapture", nil, 0, 0, 0) > 0 else { return false }
        let made = (try? file.resourceValues(forKeys: [.creationDateKey]))?.creationDate ?? Date()
        return Date().timeIntervalSince(made) < 180     // not an old one moved here
    }

    private func take(_ file: URL) async {
        for _ in 0..<4 {
            if Shots.isShot(file), let data = try? Data(contentsOf: file), let image = NSImage(data: data) {
                if takeText(from: image) { return }
                guard on else { return }
                Clips.shared.copy(Clip(image: image, app: "Screenshot"))
                NotchWindow.shared.say("Screenshot copied")
                return
            }
            try? await Task.sleep(nanoseconds: 250_000_000)
        }
    }

    // MARK: Text from the screen

    /// Opens the Mac's own screenshot tool, so NotchBar needs no Screen Recording permission.
    func openTool() {
        NotchWindow.shared.close()
        NSWorkspace.shared.open(URL(fileURLWithPath: "/System/Applications/Utilities/Screenshot.app"))
    }

    func copyText() {
        wantsText = true
        textNumber += 1
        let mine = textNumber
        if source == nil { watch() }
        openTool()
        NotchWindow.shared.say("Capture the part with the text", for: 4)
        after(120) { [weak self] in
            guard let self, self.textNumber == mine else { return }
            self.wantsText = false
            if !self.on { self.watch() }
        }
    }

    /// True when this picture was meant for reading, not for copying.
    func takeText(from image: NSImage) -> Bool {
        guard wantsText, let picture = image.cgImage(forProposedRect: nil, context: nil, hints: nil) else { return false }
        wantsText = false
        textNumber += 1
        if !on { watch() }
        Task {
            let text = await Task.detached { Shots.read(picture) }.value
            if text.isEmpty {
                NotchWindow.shared.say("No text found")
            } else {
                Clips.shared.copy(Clip(text: text, app: "Screen text"))
                NotchWindow.shared.say("Text copied")
            }
        }
        return true
    }

    nonisolated static func read(_ picture: CGImage) -> String {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        request.usesLanguageCorrection = true
        request.automaticallyDetectsLanguage = true
        try? VNImageRequestHandler(cgImage: picture).perform([request])
        return (request.results ?? []).compactMap { $0.topCandidates(1).first?.string }.joined(separator: "\n")
    }
}
