import Foundation

public enum Words {
    /// 3:07, or 1:02:09 from an hour up.
    public static func clock(_ seconds: Double) -> String {
        let s = max(0, Int(seconds.rounded(.down)))
        return s >= 3600 ? String(format: "%d:%02d:%02d", s / 3600, s % 3600 / 60, s % 60) : String(format: "%d:%02d", s / 60, s % 60)
    }

    /// 45m, 2h or 1h 15m.
    public static func span(_ minutes: Int) -> String {
        if minutes < 60 { return "\(minutes)m" }
        return minutes % 60 == 0 ? "\(minutes / 60)h" : "\(minutes / 60)h \(minutes % 60)m"
    }

    /// Text placed safely inside an AppleScript string.
    public static func appleScript(_ text: String) -> String {
        "\"" + text.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"") + "\""
    }

    public static func weather(_ code: Int) -> String {
        switch code {
        case 0: return "Clear sky"
        case 1, 2: return "Partly cloudy"
        case 3: return "Overcast"
        case 4...48: return "Fog"
        case 49...57: return "Drizzle"
        case 58...67: return "Rain"
        case 68...77: return "Snow"
        case 78...82: return "Showers"
        case 83...86: return "Snow showers"
        default: return "Thunderstorm"
        }
    }
}
