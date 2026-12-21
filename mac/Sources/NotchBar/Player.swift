import AppKit
import NotchBarCore

/// Runs a short AppleScript outside this app, so a slow player never freezes the notch.
func osascript(_ source: String) async -> (out: String, error: String) {
    await withCheckedContinuation { done in
        DispatchQueue.global(qos: .utility).async {
            let process = Process(), out = Pipe(), error = Pipe()
            process.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
            process.arguments = ["-e", source]
            process.standardOutput = out
            process.standardError = error
            do { try process.run() } catch {
                done.resume(returning: ("", error.localizedDescription))
                return
            }
            let text = out.fileHandleForReading.readDataToEndOfFile()
            let problem = error.fileHandleForReading.readDataToEndOfFile()
            process.waitUntilExit()
            done.resume(returning: (String(decoding: text, as: UTF8.self).trimmingCharacters(in: .newlines), String(decoding: problem, as: UTF8.self)))
        }
    }
}

/// Spotify and Apple Music, through the scripting commands both offer.
@MainActor
final class Player: ObservableObject {
    static let shared = Player()

    enum App: String, CaseIterable {
        case spotify = "com.spotify.client", music = "com.apple.Music"
        var name: String { self == .spotify ? "Spotify" : "Apple Music" }
    }

    struct Song: Equatable {
        var app: App
        var id: String
        var title: String
        var artist: String
        var album: String
        var length: Double
        var playing: Bool
        var art: String
    }

    @Published var song: Song?
    @Published var cover: NSImage?
    @Published var blocked: App?          // the person said no to controlling this player
    @Published var matches: [LyricMatch] = []
    @Published var choice = 0
    @Published var lyricNote = ""
    @Published var shift = 0.0
    private var position = 0.0
    private var stamp = Date()
    private var busy = false
    private var again = false

    var lyrics: LyricMatch? { matches.indices.contains(choice) ? matches[choice] : nil }

    /// Where the song is, worked out from the last answer.
    func now(_ date: Date = Date()) -> Double {
        guard let song else { return 0 }
        let t = position + (song.playing ? date.timeIntervalSince(stamp) : 0)
        return song.length > 0 ? min(max(t, 0), song.length) : max(t, 0)
    }

    func start() {
        // Both players announce changes, so there is little need to keep asking.
        for name in ["com.spotify.client.PlaybackStateChanged", "com.apple.Music.playerInfo"] {
            DistributedNotificationCenter.default().addObserver(forName: Notification.Name(name), object: nil, queue: .main) { _ in
                MainActor.assumeIsolated { Player.shared.refresh() }
            }
        }
        every(5) { [weak self] in self?.refresh() }
        refresh()
    }

    private static func question(_ app: App) -> String {
        let spotify = app == .spotify
        return """
        if application id "\(app.rawValue)" is not running then return ""
        set s to character id 31
        tell application id "\(app.rawValue)"
            if player state is stopped then return ""
            set st to "0"
            if player state is playing then set st to "1"
            set t to current track
            set len to 0
            try
                set len to (\(spotify ? "duration of t" : "(duration of t) * 1000")) as integer
            end try
            set pos to (player position * 1000) as integer
            set pic to ""
            \(spotify ? "try\nset pic to artwork url of t\nend try" : "")
            return st & s & (\(spotify ? "id" : "persistent ID") of t) & s & (name of t) & s & (artist of t) & s & (album of t) & s & len & s & pos & s & pic
        end tell
        """
    }

    private func isRunning(_ app: App) -> Bool {
        !NSRunningApplication.runningApplications(withBundleIdentifier: app.rawValue).isEmpty
    }

    func refresh() {
        let running = App.allCases.filter { isRunning($0) }
        if running.isEmpty {
            if song != nil { song = nil; cover = nil; matches = [] }
            blocked = nil
            return
        }
        if busy { again = true; return }
        busy = true
        Task {
            var found: Song?
            var at = 0.0
            var refused: App?
            for app in running {
                let answer = await osascript(Player.question(app))
                if answer.error.contains("-1743") { refused = app }
                let p = answer.out.components(separatedBy: "\u{1F}")
                guard p.count >= 8, !p[2].isEmpty else { continue }
                let s = Song(app: app, id: p[1], title: p[2], artist: p[3], album: p[4], length: (Double(p[5]) ?? 0) / 1000, playing: p[0] == "1", art: p[7])
                if found == nil || (s.playing && found?.playing == false) {
                    found = s
                    at = (Double(p[6]) ?? 0) / 1000
                }
            }
            position = at
            stamp = Date()
            blocked = found == nil ? refused : nil
            let changed = found?.id != song?.id
            if found != song { song = found }
            if changed { newSong() }
            busy = false
            if again { again = false; refresh() }
        }
    }

    private func newSong() {
        cover = nil
        matches = []
        choice = 0
        shift = 0
        lyricNote = ""
        guard let song else { return }
        Task { await loadCover(song) }
        Task { await loadLyrics(song) }
    }

    private func loadCover(_ song: Song) async {
        var data: Data?
        if song.app == .spotify {
            guard let url = URL(string: song.art), url.scheme == "https" else { return }
            data = try? await URLSession.shared.data(from: url).0
        } else {
            let file = FileManager.default.temporaryDirectory.appendingPathComponent("notchbar-cover")
            let answer = await osascript("""
            tell application id "com.apple.Music" to set d to raw data of artwork 1 of current track
            set f to open for access POSIX file \(Words.appleScript(file.path)) with write permission
            try
                set eof f to 0
                write d to f
            end try
            close access f
            """)
            if answer.error.isEmpty { data = try? Data(contentsOf: file) }
        }
        guard self.song?.id == song.id, let data, let image = NSImage(data: data) else { return }
        cover = image
    }

    private func loadLyrics(_ song: Song) async {
        guard song.length > 0, !song.id.contains(":ad:"), !song.id.contains(":episode:") else {
            lyricNote = "No lyrics for this one."
            return
        }
        lyricNote = "Looking for lyrics…"
        do {
            let found = try await Lyrics.find(title: song.title, artist: song.artist, album: song.album, seconds: song.length)
            guard self.song?.id == song.id else { return }
            matches = found
            lyricNote = found.isEmpty ? "No lyrics found for this song." : ""
        } catch {
            if self.song?.id == song.id { lyricNote = "Could not reach the lyrics service." }
        }
    }

    // MARK: Buttons

    private func tell(_ command: String) {
        guard let song else { return }
        Task {
            _ = await osascript("tell application id \"\(song.app.rawValue)\" to \(command)")
            refresh()
        }
    }

    func playPause() {
        position = now()
        stamp = Date()
        song?.playing.toggle()
        tell("playpause")
    }

    func next() { tell("next track") }
    func previous() { tell("previous track") }

    func seek(_ seconds: Double) {
        position = seconds
        stamp = Date()
        objectWillChange.send()
        tell("set player position to \(Int(seconds))")
    }

    func openApp() {
        guard let song, let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: song.app.rawValue) else { return }
        NSWorkspace.shared.open(url)
    }

    /// Sample data for the pictures.
    func sample() {
        song = Song(app: .spotify, id: "x", title: "Sample song", artist: "Sample artist", album: "Album", length: 214, playing: true, art: "")
        position = 64
        stamp = Date()
        matches = [LyricMatch(track: "", artist: "", duration: 214, instrumental: false, timed: true, lines: (0..<20).map { LyricLine(time: Double($0) * 8, text: "Lyric line number \($0 + 1)") }, score: 9)]
    }
}
