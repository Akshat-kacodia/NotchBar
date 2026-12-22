import AppKit
import SwiftUI

@main
enum Main {
    @MainActor static let delegate = AppDelegate()

    @MainActor static func main() {
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)   // no Dock icon
        app.delegate = delegate
        app.run()
    }
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    private var status: NSStatusItem?
    private var keys: HotKeys?

    func applicationDidFinishLaunching(_ notification: Notification) {
        // "--pictures <folder>" draws every tab with sample data and quits.
        let words = CommandLine.arguments
        if let at = words.firstIndex(of: "--pictures"), at + 1 < words.count {
            Pictures.draw(into: URL(fileURLWithPath: words[at + 1]))
            exit(0)
        }
        makeEditMenu()
        makeStatusItem()
        NotchWindow.shared.start()
        Player.shared.start()
        Clips.shared.start()
        Shots.shared.start()
        Planner.shared.start()
        Machine.shared.start()
        Weather.shared.start()
        Agents.shared.start()
        keys = HotKeys { id in NotchWindow.shared.toggle(id == 1 ? .home : .clipboard) }
    }

    /// Opening the app again shows the notch.
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        NotchWindow.shared.show(.home)
        return false
    }

    /// Without an Edit menu, Command-C and Command-V do nothing in text boxes.
    private func makeEditMenu() {
        let edit = NSMenu(title: "Edit")
        edit.addItem(withTitle: "Undo", action: Selector(("undo:")), keyEquivalent: "z")
        edit.addItem(withTitle: "Cut", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        edit.addItem(withTitle: "Copy", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        edit.addItem(withTitle: "Paste", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        edit.addItem(withTitle: "Select All", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        let main = NSMenu()
        main.addItem(NSMenuItem())
        let item = NSMenuItem()
        item.submenu = edit
        main.addItem(item)
        NSApplication.shared.mainMenu = main
    }

    private func makeStatusItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.button?.image = NSImage(systemSymbolName: "waveform", accessibilityDescription: "NotchBar")
        let menu = NSMenu()
        for (title, action, key) in [("Open NotchBar", #selector(openHome), ""), ("Settings", #selector(openSettings), ","), ("Quit NotchBar", #selector(quit), "q")] {
            let entry = NSMenuItem(title: title, action: action, keyEquivalent: key)
            entry.target = self
            menu.addItem(entry)
        }
        item.menu = menu
        status = item
    }

    @objc private func openHome() { NotchWindow.shared.show(.home) }
    @objc private func openSettings() { NotchWindow.shared.show(.settings) }
    @objc private func quit() { NSApplication.shared.terminate(nil) }
}

/// Repeats something on the main thread, also while a menu is open or a file is dragged.
@MainActor @discardableResult
func every(_ seconds: Double, _ body: @escaping @MainActor () -> Void) -> Timer {
    let timer = Timer(timeInterval: seconds, repeats: true) { _ in MainActor.assumeIsolated { body() } }
    RunLoop.main.add(timer, forMode: .common)
    return timer
}

@MainActor
func after(_ seconds: Double, _ body: @escaping @MainActor () -> Void) {
    Task { @MainActor in
        try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
        body()
    }
}

/// What NotchBar remembers, in ~/Library/Preferences on this Mac only.
enum Keep {
    static func load<T: Decodable>(_ key: String, _ fallback: T) -> T {
        guard let data = UserDefaults.standard.data(forKey: key) else { return fallback }
        return (try? JSONDecoder().decode(T.self, from: data)) ?? fallback
    }

    static func save<T: Encodable>(_ key: String, _ value: T) {
        if let data = try? JSONEncoder().encode(value) { UserDefaults.standard.set(data, forKey: key) }
    }
}
