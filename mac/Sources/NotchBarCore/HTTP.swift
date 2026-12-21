import Foundation

/// The small part of HTTP needed to hand a file to a phone.
public enum HTTP {
    public struct Request: Equatable {
        public let method: String
        public let path: String
        public let range: String?
    }

    public static func parse(_ head: String) -> Request? {
        let lines = head.components(separatedBy: "\r\n")
        let first = (lines.first ?? "").components(separatedBy: " ")
        guard first.count == 3 else { return nil }
        let range = lines.first { $0.lowercased().hasPrefix("range:") }.map { String($0.dropFirst(6)).trimmingCharacters(in: .whitespaces) }
        return Request(method: first[0], path: first[1].components(separatedBy: "?")[0], range: range)
    }

    public enum Slice: Equatable {
        case whole
        case part(UInt64, UInt64)   // first and last byte
        case impossible
    }

    /// Understands "bytes=a-b", "bytes=a-" and "bytes=-n". Anything else means the whole file.
    public static func slice(_ range: String?, size: UInt64) -> Slice {
        guard let range, range.hasPrefix("bytes="), !range.contains(",") else { return .whole }
        let ends = range.dropFirst(6).split(separator: "-", maxSplits: 1, omittingEmptySubsequences: false)
        guard ends.count == 2 else { return .whole }
        if ends[0].isEmpty {
            guard let n = UInt64(ends[1]), n > 0 else { return .whole }
            return size == 0 ? .impossible : .part(size > n ? size - n : 0, size - 1)
        }
        guard let from = UInt64(ends[0]) else { return .whole }
        var to = size == 0 ? 0 : size - 1
        if !ends[1].isEmpty {
            guard let end = UInt64(ends[1]) else { return .whole }
            to = min(to, end)
        }
        return from >= size || to < from ? .impossible : .part(from, to)
    }

    public static func mime(_ name: String) -> String {
        switch (name as NSString).pathExtension.lowercased() {
        case "apk": return "application/vnd.android.package-archive"
        case "mp4": return "video/mp4"
        case "mov": return "video/quicktime"
        case "pdf": return "application/pdf"
        case "jpg", "jpeg": return "image/jpeg"
        case "png": return "image/png"
        case "zip": return "application/zip"
        default: return "application/octet-stream"
        }
    }

    public static func escape(_ text: String) -> String {
        text.replacingOccurrences(of: "&", with: "&amp;").replacingOccurrences(of: "<", with: "&lt;")
            .replacingOccurrences(of: ">", with: "&gt;").replacingOccurrences(of: "\"", with: "&quot;")
    }

    /// A file name for the Content-Disposition header.
    public static func headerName(_ name: String) -> String {
        name.addingPercentEncoding(withAllowedCharacters: CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")) ?? "file"
    }
}
