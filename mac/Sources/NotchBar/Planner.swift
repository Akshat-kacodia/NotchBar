import AppKit

struct Plan: Codable, Identifiable {
    var id = UUID()
    var date: Date
    var text: String
    var timed: Bool
    var done = false
    var told = false
}

/// Notes and dated plans, with a reminder in the notch.
@MainActor
final class Planner: ObservableObject {
    static let shared = Planner()
    @Published var plans: [Plan] = Keep.load("plans", []) { didSet { Keep.save("plans", plans) } }
    @Published var note: String = Keep.load("note", "") { didSet { Keep.save("note", note) } }

    func start() {
        let old = Calendar.current.date(byAdding: .month, value: -3, to: Date()) ?? Date.distantPast
        plans.removeAll { $0.date < old }
        every(10) { [weak self] in self?.remind() }
    }

    func on(_ day: Date) -> [Plan] {
        plans.filter { Calendar.current.isDate($0.date, inSameDayAs: day) }
            .sorted { ($0.timed ? 1 : 0, $0.date) < ($1.timed ? 1 : 0, $1.date) }
    }

    private func remind() {
        let now = Date()
        for i in plans.indices where plans[i].timed && !plans[i].told && !plans[i].done && plans[i].date <= now {
            plans[i].told = true
            // Say nothing about plans that passed long ago while the Mac was off.
            guard now.timeIntervalSince(plans[i].date) < 3600 else { continue }
            NotchWindow.shared.say(plans[i].text, for: 12)
            NSSound(named: "Glass")?.play()
        }
    }
}

/// A plain focus timer.
@MainActor
final class Focus: ObservableObject {
    static let shared = Focus()
    @Published var minutes = Keep.load("focusMinutes", 25) { didSet { Keep.save("focusMinutes", minutes) } }
    @Published var goal = ""
    @Published private(set) var ends: Date?
    @Published private(set) var paused: Double?
    @Published private var days = Keep.load("focusDays", [String: Double]()) { didSet { Keep.save("focusDays", days) } }
    private var timer: Timer?
    private var length = 0.0

    var running: Bool { ends != nil }
    var active: Bool { ends != nil || paused != nil }
    var left: Double { paused ?? max(0, ends?.timeIntervalSinceNow ?? 0) }
    var part: Double { length > 0 ? 1 - left / length : 0 }

    private func key(_ day: Date) -> String {
        let p = Calendar.current.dateComponents([.year, .month, .day], from: day)
        return "\(p.year ?? 0)-\(p.month ?? 0)-\(p.day ?? 0)"
    }

    func total(_ day: Date) -> Int { Int((days[key(day)] ?? 0) / 60) }

    func begin() {
        length = Double(minutes) * 60
        run(length)
    }

    private func run(_ seconds: Double) {
        paused = nil
        ends = Date().addingTimeInterval(seconds)
        timer?.invalidate()
        timer = every(0.5) { [weak self] in
            guard let self, self.left <= 0 else { return }
            self.stop()
            NSSound(named: "Glass")?.play()
            NotchWindow.shared.say("Focus done. Take a break.", for: 10)
        }
    }

    func pause() {
        let rest = left
        timer?.invalidate()
        ends = nil
        paused = rest
    }

    func resume() { if let rest = paused { run(rest) } }

    func stop() {
        days[key(Date()), default: 0] += max(0, length - left)
        timer?.invalidate()
        ends = nil
        paused = nil
        length = 0
    }
}
