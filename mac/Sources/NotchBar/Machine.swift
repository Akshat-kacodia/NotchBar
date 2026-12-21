import AppKit
import AudioToolbox
import CoreAudio
import IOKit.ps
import NotchBarCore
import ServiceManagement

/// Battery, sound and a few switches.
@MainActor
final class Machine: ObservableObject {
    static let shared = Machine()
    @Published var battery: Int?
    @Published var charging = false
    @Published var volume = 0.5
    @Published var hasVolume = true
    @Published var awake = false
    @Published var atLogin = false
    @Published private(set) var hidden: [NSRunningApplication] = []
    private var activity: NSObjectProtocol?

    func start() {
        refresh()
        every(30) { [weak self] in self?.refresh() }
    }

    func refresh() {
        readBattery()
        if let v = Machine.readVolume() { hasVolume = true; if abs(v - volume) > 0.005 { volume = v } } else { hasVolume = false }
        atLogin = SMAppService.mainApp.status == .enabled
    }

    private func readBattery() {
        guard let blob = IOPSCopyPowerSourcesInfo()?.takeRetainedValue(),
              let list = IOPSCopyPowerSourcesList(blob)?.takeRetainedValue() as? [CFTypeRef] else { return }
        for source in list {
            guard let info = IOPSGetPowerSourceDescription(blob, source)?.takeUnretainedValue() as? [String: Any],
                  info[kIOPSTypeKey] as? String == kIOPSInternalBatteryType,
                  let now = info[kIOPSCurrentCapacityKey] as? Int, let full = info[kIOPSMaxCapacityKey] as? Int, full > 0 else { continue }
            battery = now * 100 / full
            charging = info[kIOPSPowerSourceStateKey] as? String == kIOPSACPowerValue
            return
        }
        battery = nil
    }

    // MARK: Volume

    private static func speaker() -> AudioObjectID? {
        var where_ = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDefaultOutputDevice, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
        var id = AudioObjectID(0)
        var size = UInt32(MemoryLayout<AudioObjectID>.size)
        guard AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &where_, 0, nil, &size, &id) == noErr, id != 0 else { return nil }
        return id
    }

    private static func volumeAddress() -> AudioObjectPropertyAddress {
        AudioObjectPropertyAddress(mSelector: kAudioHardwareServiceDeviceProperty_VirtualMainVolume, mScope: kAudioDevicePropertyScopeOutput, mElement: kAudioObjectPropertyElementMain)
    }

    private static func readVolume() -> Double? {
        guard let id = speaker() else { return nil }
        var where_ = volumeAddress()
        var value = Float32(0)
        var size = UInt32(MemoryLayout<Float32>.size)
        guard AudioObjectGetPropertyData(id, &where_, 0, nil, &size, &value) == noErr else { return nil }
        return Double(value)
    }

    func setVolume(_ value: Double) {
        volume = value
        guard let id = Machine.speaker() else { return }
        var where_ = Machine.volumeAddress()
        var level = Float32(value)
        AudioObjectSetPropertyData(id, &where_, 0, nil, UInt32(MemoryLayout<Float32>.size), &level)
    }

    // MARK: Switches

    func setAwake(_ on: Bool) {
        if let activity { ProcessInfo.processInfo.endActivity(activity) }
        activity = on ? ProcessInfo.processInfo.beginActivity(options: [.idleDisplaySleepDisabled, .idleSystemSleepDisabled], reason: "Keep awake") : nil
        awake = on
    }

    func setAtLogin(_ on: Bool) {
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
        } catch { NotchWindow.shared.say("Move NotchBar to Applications first") }
        if SMAppService.mainApp.status == .requiresApproval { SMAppService.openSystemSettingsLoginItems() }
        atLogin = SMAppService.mainApp.status == .enabled
    }

    /// Like Windows + D: hides every window, and brings them back the second time.
    func showDesktop() {
        if !hidden.isEmpty {
            hidden.forEach { $0.unhide() }
            hidden = []
            return
        }
        let open = NSWorkspace.shared.runningApplications.filter { $0.activationPolicy == .regular && !$0.isHidden }
        open.forEach { $0.hide() }
        hidden = open
    }

    static func openPrivacy(_ page: String) {
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?\(page)") { NSWorkspace.shared.open(url) }
    }
}

/// Weather from Open-Meteo for the city typed in Settings. Your location is never read.
@MainActor
final class Weather: ObservableObject {
    static let shared = Weather()

    struct Place: Codable { var name: String; var latitude: Double; var longitude: Double }
    private struct Places: Decodable { var results: [Place]? }
    private struct Answer: Decodable {
        struct Current: Decodable { var temperature_2m: Double; var weather_code: Int; var is_day: Int }
        struct Daily: Decodable { var temperature_2m_max: [Double]; var temperature_2m_min: [Double] }
        var current: Current
        var daily: Daily
    }

    @Published var place: Place? = Keep.load("place", nil) { didSet { Keep.save("place", place) } }
    @Published var degrees: Int?
    @Published var words = ""
    @Published var icon = "cloud"
    @Published var range = ""
    @Published var problem = ""

    func start() {
        load()
        every(1200) { [weak self] in self?.load() }
    }

    func find(_ city: String) {
        problem = ""
        Task {
            var url = URLComponents(string: "https://geocoding-api.open-meteo.com/v1/search")!
            url.queryItems = [URLQueryItem(name: "name", value: city), URLQueryItem(name: "count", value: "1")]
            guard let data = try? await URLSession.shared.data(from: url.url!).0 else { problem = "Could not reach the weather service."; return }
            guard let first = (try? JSONDecoder().decode(Places.self, from: data))?.results?.first else { problem = "City not found."; return }
            place = first
            load()
        }
    }

    func load() {
        guard let place else { return }
        let unit = Locale.current.measurementSystem == .us ? "fahrenheit" : "celsius"
        guard let url = URL(string: "https://api.open-meteo.com/v1/forecast?latitude=\(place.latitude)&longitude=\(place.longitude)&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&forecast_days=1&timezone=auto&temperature_unit=\(unit)") else { return }
        Task {
            guard let data = try? await URLSession.shared.data(from: url).0, let a = try? JSONDecoder().decode(Answer.self, from: data) else { return }
            degrees = Int(a.current.temperature_2m.rounded())
            words = Words.weather(a.current.weather_code)
            icon = Weather.symbol(a.current.weather_code, day: a.current.is_day == 1)
            if let high = a.daily.temperature_2m_max.first, let low = a.daily.temperature_2m_min.first {
                range = "\(Int(high.rounded()))° / \(Int(low.rounded()))°"
            }
        }
    }

    private static func symbol(_ code: Int, day: Bool) -> String {
        switch code {
        case 0: return day ? "sun.max.fill" : "moon.stars.fill"
        case 1, 2: return day ? "cloud.sun.fill" : "cloud.moon.fill"
        case 3: return "cloud.fill"
        case 4...48: return "cloud.fog.fill"
        case 49...67, 78...82: return "cloud.rain.fill"
        case 68...77, 83...86: return "cloud.snow.fill"
        default: return "cloud.bolt.rain.fill"
        }
    }
}
