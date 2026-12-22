import Foundation

/// What a Claude Code permission request asks for, in words for the card.
public struct AgentSummary: Equatable, Sendable {
    public var headline: String
    public var detail: String
    public var extra: String
    public var folder: String

    public init(headline: String, detail: String, extra: String, folder: String) {
        self.headline = headline
        self.detail = detail
        self.extra = extra
        self.folder = folder
    }
}

public enum AgentRequest {
    /// Nil when this is not a permission request.
    public static func describe(_ request: [String: Any]) -> AgentSummary? {
        guard request["hook_event_name"] as? String == "PermissionRequest" else { return nil }
        let tool = request["tool_name"] as? String ?? ""
        let input = request["tool_input"] as? [String: Any] ?? [:]
        func text(_ key: String) -> String { input[key].map { "\($0)" } ?? "" }
        let cwd = (request["cwd"] as? String ?? "").trimmingCharacters(in: CharacterSet(charactersIn: "/\\"))
        let folder = cwd.split(whereSeparator: { $0 == "/" || $0 == "\\" }).last.map(String.init) ?? ""
        var s = AgentSummary(headline: "", detail: "", extra: "", folder: folder)
        switch tool {
        case "Bash", "PowerShell": s.headline = "Run a command"; s.detail = text("command"); s.extra = text("description")
        case "Edit", "MultiEdit": s.headline = "Edit a file"; s.detail = text("file_path")
        case "Write": s.headline = "Write a file"; s.detail = text("file_path")
        case "NotebookEdit": s.headline = "Edit a notebook"; s.detail = text("notebook_path")
        case "Read": s.headline = "Read a file"; s.detail = text("file_path")
        case "WebFetch": s.headline = "Open a web page"; s.detail = text("url"); s.extra = text("prompt")
        case "WebSearch": s.headline = "Search the web"; s.detail = text("query")
        default:
            let parts = tool.components(separatedBy: "__")
            s.headline = parts.count == 3 && parts[0] == "mcp" ? "Use \(parts[2]) from \(parts[1])" : "Use " + (tool.isEmpty ? "a tool" : tool)
        }
        if s.detail.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, !input.isEmpty,
           let data = try? JSONSerialization.data(withJSONObject: input, options: [.sortedKeys]) {
            s.detail = String(decoding: data, as: UTF8.self)
        }
        if s.detail.count > 4000 { s.detail = String(s.detail.prefix(4000)) + " …" }
        if s.extra.count > 300 { s.extra = String(s.extra.prefix(300)) + "…" }
        return s
    }

    /// The answer Claude Code reads: "allow", "deny", or nil to let the terminal ask.
    public static func decision(_ behavior: String?) -> String? {
        guard let behavior else { return nil }
        let message = behavior == "deny" ? ",\"message\":\"The user denied this from NotchBar.\"" : ""
        return "{\"hookSpecificOutput\":{\"hookEventName\":\"PermissionRequest\",\"decision\":{\"behavior\":\"\(behavior)\"\(message)}}}"
    }
}

/// Adds or removes NotchBar's hook in Claude Code's settings.json, keeping everything else.
public enum ClaudeHook {
    public static let marker = "NotchBar/claude-hook"

    public enum Problem: Error { case unreadable }

    public static func isConnected(_ settings: Data?) -> Bool {
        settings.map { String(decoding: $0, as: UTF8.self).contains(marker) } ?? false
    }

    /// command nil removes the hook.
    public static func update(_ settings: Data?, command: String?, timeout: Int) throws -> Data {
        var root: [String: Any] = [:]
        if let settings, !String(decoding: settings, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            guard let parsed = (try? JSONSerialization.jsonObject(with: settings)) as? [String: Any] else { throw Problem.unreadable }
            root = parsed
        }
        var hooks = root["hooks"] as? [String: Any] ?? [:]
        var list = hooks["PermissionRequest"] as? [Any] ?? []
        list.removeAll { entry in
            guard let data = try? JSONSerialization.data(withJSONObject: entry) else { return false }
            return String(decoding: data, as: UTF8.self).replacingOccurrences(of: "\\/", with: "/").contains(marker)
        }
        if let command {
            list.append(["hooks": [["type": "command", "command": command, "timeout": timeout]]])
        }
        if list.isEmpty { hooks.removeValue(forKey: "PermissionRequest") } else { hooks["PermissionRequest"] = list }
        if hooks.isEmpty { root.removeValue(forKey: "hooks") } else { root["hooks"] = hooks }
        var data = try JSONSerialization.data(withJSONObject: root, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes])
        data.append(10)
        return data
    }
}
