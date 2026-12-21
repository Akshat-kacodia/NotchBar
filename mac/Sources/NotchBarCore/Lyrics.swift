import Foundation

public struct LyricLine: Equatable, Sendable {
    public let time: Double
    public let text: String
    public init(time: Double, text: String) { self.time = time; self.text = text }
}

public struct LyricMatch: Sendable {
    public var track: String
    public var artist: String
    public var duration: Double
    public var instrumental: Bool
    public var timed: Bool
    public var lines: [LyricLine]
    public var score: Double

    public init(track: String, artist: String, duration: Double, instrumental: Bool, timed: Bool, lines: [LyricLine], score: Double) {
        self.track = track
        self.artist = artist
        self.duration = duration
        self.instrumental = instrumental
        self.timed = timed
        self.lines = lines
        self.score = score
    }
}

/// Finds lyrics on LRCLIB (lrclib.net), a free community database.
/// It receives a song's title, artist, album and length, and nothing else.
public enum Lyrics {
    struct Record: Decodable {
        var trackName: String?
        var artistName: String?
        var duration: Double?
        var instrumental: Bool?
        var plainLyrics: String?
        var syncedLyrics: String?
    }

    static func replace(_ text: String, _ pattern: String, with value: String = "") -> String {
        text.replacingOccurrences(of: pattern, with: value, options: [.regularExpression, .caseInsensitive])
    }

    /// The song's own name, without "- 2011 Remaster" or "(feat. ...)".
    public static func coreTitle(_ title: String) -> String {
        var s = replace(title, #"\s*[\(\[]\s*(feat|ft|with|from)\b[^\)\]]*[\)\]]"#)
        s = replace(s, #"\s*[\(\[][^\)\]]*\b(remaster(ed)?|official|audio|video|lyrics?)\b[^\)\]]*[\)\]]"#)
        s = replace(s, #"\s+[-–]\s+[^-–]*\b(remaster(ed)?|remix(ed)?|mono|stereo|version|edit|mix|live|from|soundtrack|bonus track)\b.*$"#)
        s = s.trimmingCharacters(in: .whitespaces)
        return s.isEmpty ? title : s
    }

    public static func firstArtist(_ artist: String) -> String {
        let cut = replace(artist, #"(\s*[,;]\s*|\s+(feat\.?|ft\.?)\s+).*$"#)
        return cut.trimmingCharacters(in: .whitespaces)
    }

    /// Letters and digits only, without accents, for comparing names.
    static func key(_ text: String) -> String {
        let folded = text.folding(options: [.diacriticInsensitive, .caseInsensitive], locale: Locale(identifier: "en_US"))
        return String(folded.unicodeScalars.filter { CharacterSet.alphanumerics.contains($0) || CharacterSet.nonBaseCharacters.contains($0) })
    }

    /// Reads "[01:02.50] text". Several times on one line are allowed.
    public static func parse(_ lrc: String) -> [LyricLine] {
        guard let stamp = try? NSRegularExpression(pattern: #"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]"#) else { return [] }
        var lines: [LyricLine] = []
        for raw in lrc.components(separatedBy: .newlines) {
            let line = raw.trimmingCharacters(in: .whitespaces) as NSString
            var end = 0
            var times: [Double] = []
            while let m = stamp.firstMatch(in: line as String, options: .anchored, range: NSRange(location: end, length: line.length - end)) {
                let minutes = Double(line.substring(with: m.range(at: 1))) ?? 0
                let seconds = Double(line.substring(with: m.range(at: 2))) ?? 0
                let part = m.range(at: 3)
                let fraction = part.location == NSNotFound ? 0 : Double("0." + line.substring(with: part)) ?? 0
                times.append(minutes * 60 + seconds + fraction)
                end = m.range.location + m.range.length
                while end < line.length, line.character(at: end) == 32 { end += 1 }
            }
            guard !times.isEmpty else { continue }
            let text = replace(line.substring(from: end), #"<\d+:\d+(\.\d+)?>\s*"#).trimmingCharacters(in: .whitespaces)
            lines += times.map { LyricLine(time: $0, text: text) }
        }
        return lines.enumerated().sorted { ($0.element.time, $0.offset) < ($1.element.time, $1.offset) }.map { $0.element }
    }

    /// The last line that has started, or nil before the first one.
    public static func index(in lines: [LyricLine], at time: Double) -> Int? {
        lines.lastIndex { $0.time <= time }
    }

    /// How well a result fits. Nil means it is some other song.
    public static func rate(track: String, artist found: String, duration: Double, timed: Bool,
                            title: String, artist: String, seconds: Double) -> Double? {
        let all = key(title + artist)
        let short = key(coreTitle(track))
        guard short.count > 1, all.contains(short) else { return nil }
        let first = key(firstArtist(artist)), theirs = key(found)
        let sameArtist = first.isEmpty || theirs.contains(first) || (theirs.count > 2 && key(artist).contains(theirs))
        let gap = seconds > 0 && duration > 0 ? abs(seconds - duration) : 20
        // The artist is known for certain, so a stranger's song must at least match in length.
        guard sameArtist || gap <= 3 else { return nil }
        var score = 3.0
        if sameArtist { score += 3 }
        if gap <= 3 { score += 3 } else if gap <= 12 { score += 1.5 } else if gap > 90 { score -= 2 }
        if timed { score += 1.5 }
        return score
    }

    static func match(_ r: Record, title: String, artist: String, seconds: Double, extra: Double) -> LyricMatch? {
        var lines = parse(r.syncedLyrics ?? "")
        let timed = lines.count > 1
        if !timed { lines = (r.plainLyrics ?? "").components(separatedBy: .newlines).map { LyricLine(time: 0, text: $0.trimmingCharacters(in: .whitespaces)) } }
        let instrumental = r.instrumental ?? false
        guard instrumental || lines.contains(where: { !$0.text.isEmpty }) else { return nil }
        guard let score = rate(track: r.trackName ?? "", artist: r.artistName ?? "", duration: r.duration ?? 0, timed: timed,
                               title: title, artist: artist, seconds: seconds) else { return nil }
        return LyricMatch(track: r.trackName ?? "", artist: r.artistName ?? "", duration: r.duration ?? 0,
                          instrumental: instrumental, timed: timed, lines: lines, score: score + extra)
    }

    static func fetch<T: Decodable>(_ path: String, _ query: [String: String], as type: T.Type) async throws -> T? {
        var parts = URLComponents(string: "https://lrclib.net/api/" + path)!
        parts.queryItems = query.map { URLQueryItem(name: $0.key, value: $0.value) }
        // URLComponents leaves "+" alone, but servers read it as a space.
        parts.percentEncodedQuery = parts.percentEncodedQuery?.replacingOccurrences(of: "+", with: "%2B")
        var request = URLRequest(url: parts.url!, timeoutInterval: 10)
        request.setValue("NotchBar/1.0 (personal notch app)", forHTTPHeaderField: "User-Agent")
        let (data, response) = try await URLSession.shared.data(for: request)
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        if status == 404 { return nil }
        guard status == 200 else { throw URLError(.badServerResponse) }
        return try JSONDecoder().decode(T.self, from: data)
    }

    /// Best first. Empty when nothing convincing was found. Throws when the service cannot be reached.
    public static func find(title: String, artist: String, album: String, seconds: Double) async throws -> [LyricMatch] {
        var good: [LyricMatch] = []
        if !artist.isEmpty, seconds > 0,
           let hit = try await fetch("get", ["track_name": title, "artist_name": artist, "album_name": album, "duration": String(Int(seconds.rounded()))], as: Record.self),
           let m = match(hit, title: title, artist: artist, seconds: seconds, extra: 4) {
            good.append(m)
        }
        if !good.contains(where: { $0.timed }) {
            let core = coreTitle(title), first = firstArtist(artist)
            var tries: [[String: String]] = [["q": (core + " " + first).trimmingCharacters(in: .whitespaces)]]
            if !first.isEmpty { tries.insert(["track_name": core, "artist_name": first], at: 0) }
            for q in tries {
                let found = try await fetch("search", q, as: [Record].self) ?? []
                good += found.compactMap { match($0, title: title, artist: artist, seconds: seconds, extra: 0) }
                if good.contains(where: { $0.timed && $0.score >= 7 }) { break }
            }
        }
        var seen = Set<String>()
        return good.sorted { $0.score > $1.score }
            .filter { seen.insert($0.lines.prefix(6).map(\.text).joined(separator: "\n")).inserted }
            .prefix(8).map { $0 }
    }
}
