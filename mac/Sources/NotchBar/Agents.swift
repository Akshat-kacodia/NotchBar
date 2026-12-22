import AppKit
import Network
import NotchBarCore

/// One answer, sent at most once: when a button is pressed, the time runs out, or Claude Code goes away.
final class AgentReply: @unchecked Sendable {
    private let lock = NSLock()
    private let connection: NWConnection
    private let proof: String
    private var done = false
    private var ended: (@Sendable () -> Void)?

    /// proof is the first line of every answer, so the helper knows the answer comes from NotchBar.
    init(_ connection: NWConnection, proof: String) { self.connection = connection; self.proof = proof }

    /// Runs once the request is over. Runs at once if it already is.
    func onEnd(_ body: @escaping @Sendable () -> Void) {
        lock.lock()
        let over = done
        if !over { ended = body }
        lock.unlock()
        if over { body() }
    }

    func send(_ text: String?) {
        lock.lock()
        if done { lock.unlock(); return }
        done = true
        let end = ended
        lock.unlock()
        let c = connection
        if let text {
            c.send(content: Data((proof + text).utf8), contentContext: .finalMessage, isComplete: true, completion: .contentProcessed { _ in c.cancel() })
        } else {
            c.cancel()     // nothing printed: the terminal asks as usual
        }
        end?()
    }
}

/// Listens on this Mac only. Each request starts with "NOTCHBAR1 <secret> <length>" on its own line.
final class AgentServer: @unchecked Sendable {
    private let queue = DispatchQueue(label: "notchbar.agents")
    private let listener: NWListener
    let token = (0..<3).map { _ in UUID().uuidString.replacingOccurrences(of: "-", with: "") }.joined().lowercased()
    var onAsk: (@Sendable (Data, AgentReply) -> Void)?

    init() throws {
        let p = NWParameters.tcp
        p.requiredInterfaceType = .loopback
        p.acceptLocalOnly = true
        listener = try NWListener(using: p)
    }

    func start(_ ready: @escaping @Sendable (UInt16?) -> Void) {
        listener.stateUpdateHandler = { [weak self] state in
            switch state {
            case .ready: ready(self?.listener.port?.rawValue)
            case .failed: ready(nil)
            default: break
            }
        }
        listener.newConnectionHandler = { [weak self] c in
            guard let self else { return }
            c.start(queue: self.queue)
            self.readHead(c, Data())
        }
        listener.start(queue: queue)
    }

    private func readHead(_ c: NWConnection, _ sofar: Data) {
        c.receive(minimumIncompleteLength: 1, maximumLength: 65_536) { [weak self] data, _, complete, error in
            guard let self else { return }
            let all = Data(sofar + (data ?? Data()))
            if let nl = all.firstIndex(of: 10) {
                let words = String(decoding: all[all.startIndex..<nl], as: UTF8.self).split(separator: " ")
                guard words.count == 3, words[0] == "NOTCHBAR1", words[1] == self.token, let length = Int(words[2]), length >= 0, length < 4 << 20 else {
                    c.cancel(); return
                }
                self.readBody(c, Data(all[(nl + 1)...]), length)
            } else if complete || error != nil || all.count > 300 {
                c.cancel()
            } else {
                self.readHead(c, all)
            }
        }
    }

    private func readBody(_ c: NWConnection, _ have: Data, _ length: Int) {
        if have.count >= length {
            let reply = AgentReply(c, proof: "NOTCHBAR1 \(token)\n")
            // The helper keeps the connection open while it waits, so a close means Claude Code gave up.
            c.receive(minimumIncompleteLength: 1, maximumLength: 1) { _, _, complete, error in
                if complete || error != nil { reply.send(nil) }
            }
            onAsk?(Data(have.prefix(length)), reply)
            return
        }
        c.receive(minimumIncompleteLength: 1, maximumLength: 1 << 20) { [weak self] data, _, complete, error in
            guard let self, let data, error == nil else { c.cancel(); return }
            if complete && have.count + data.count < length { c.cancel(); return }
            self.readBody(c, have + data, length)
        }
    }
}

struct AgentAsk: Identifiable {
    let id = UUID()
    var summary: AgentSummary
}

/// Claude Code permission requests, answered from the notch.
@MainActor
final class Agents: ObservableObject {
    static let shared = Agents()
    static let wait = 180.0      // then the terminal asks instead

    @Published var asks: [AgentAsk] = []
    @Published var connected = false
    @Published var note = ""
    private var replies: [UUID: AgentReply] = [:]
    private var server: AgentServer?

    private static var folder: URL {
        FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support/NotchBar")
    }
    private static var script: URL { folder.appendingPathComponent("claude-hook.sh") }
    private static var settings: URL { FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".claude/settings.json") }

    var waiting: Bool { !asks.isEmpty && NotchState.shared.tab == .agent }

    func start() {
        connected = ClaudeHook.isConnected(try? Data(contentsOf: Agents.settings))
        // Keeps the helper script up to date after an update.
        if connected { Agents.writePrivate(Data(Agents.hook.utf8), to: Agents.script, mode: 0o755) }
        do {
            let s = try AgentServer()
            s.onAsk = { body, reply in Task { @MainActor in Agents.shared.add(body, reply) } }
            let token = s.token
            s.start { port in
                guard let port else { return }
                Task { @MainActor in Agents.writePrivate(Data("\(port) \(token)\n".utf8), to: Agents.folder.appendingPathComponent("agent.txt"), mode: 0o600) }
            }
            server = s
        } catch {
            NSLog("NotchBar agents: \(error)")
        }
    }

    private static func writePrivate(_ data: Data, to url: URL, mode: Int) {
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? data.write(to: url, options: .atomic)
        try? FileManager.default.setAttributes([.posixPermissions: mode], ofItemAtPath: url.path)
    }

    private func add(_ body: Data, _ reply: AgentReply) {
        guard let request = (try? JSONSerialization.jsonObject(with: body)) as? [String: Any],
              let summary = AgentRequest.describe(request) else { reply.send(nil); return }
        let ask = AgentAsk(summary: summary)
        let id = ask.id
        replies[id] = reply
        asks.append(ask)
        reply.onEnd { Task { @MainActor in Agents.shared.drop(id) } }
        if asks.count == 1 { NSSound(named: "Ping")?.play() }
        NotchWindow.shared.show(.agent, held: false)
        after(Agents.wait) { reply.send(nil) }
    }

    func answer(_ ask: AgentAsk, _ behavior: String?) {
        replies[ask.id]?.send(AgentRequest.decision(behavior))
    }

    private func drop(_ id: UUID) {
        replies[id] = nil
        asks.removeAll { $0.id == id }
        if asks.isEmpty && NotchState.shared.tab == .agent { NotchWindow.shared.close() }
    }

    // MARK: Connecting

    /// Claude Code runs this script for each request. It passes the request on and prints the answer.
    private static let hook = """
    #!/bin/bash
    # NotchBar: passes a Claude Code permission request to the notch and prints the answer.
    # Printing nothing makes Claude Code ask in the terminal as usual.
    f="$HOME/Library/Application Support/NotchBar/agent.txt"
    { read -r port token < "$f"; } 2>/dev/null || exit 0
    body=$(cat)
    len=$(printf '%s' "$body" | LC_ALL=C wc -c | tr -d ' ')
    { exec 3<>"/dev/tcp/127.0.0.1/$port"; } 2>/dev/null || exit 0
    printf 'NOTCHBAR1 %s %s\\n%s' "$token" "$len" "$body" >&3 2>/dev/null || exit 0
    # Something else could be listening on that port if NotchBar stopped, so pass on only
    # an answer whose first line is the secret, which only NotchBar knows.
    { IFS= read -r first <&3; } 2>/dev/null || exit 0
    [ "$first" = "NOTCHBAR1 $token" ] || exit 0
    # exec, so stopping this script closes the connection and NotchBar removes the card.
    exec cat <&3 2>/dev/null

    """

    func connect(_ on: Bool) {
        note = ""
        do {
            if on { Agents.writePrivate(Data(Agents.hook.utf8), to: Agents.script, mode: 0o755) }
            let file = Agents.settings
            let old = try? Data(contentsOf: file)
            if let old, !FileManager.default.fileExists(atPath: file.path + ".before-notchbar") {
                try? old.write(to: URL(fileURLWithPath: file.path + ".before-notchbar"))
            }
            let new = try ClaudeHook.update(old, command: on ? "\"\(Agents.script.path)\"" : nil, timeout: Int(Agents.wait) + 30)
            try FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
            try new.write(to: file, options: .atomic)
            connected = on
            if on { note = "Connected. New Claude Code sessions send their requests here." }
        } catch ClaudeHook.Problem.unreadable {
            note = "Claude Code's settings.json could not be read, so it was left alone."
        } catch {
            note = "Could not change Claude Code's settings: \(error.localizedDescription)"
        }
    }

    /// Sample data for the pictures.
    func sample() {
        asks = [AgentAsk(summary: AgentSummary(headline: "Run a command", detail: "git push --force origin main", extra: "Push the rebased branch", folder: "topbar"))]
    }
}
