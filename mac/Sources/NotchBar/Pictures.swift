import AppKit
import SwiftUI

/// Draws each tab to a PNG with sample data, so a build can be looked at without a Mac at hand.
@MainActor
enum Pictures {
    static func draw(into folder: URL) {
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let state = NotchState.shared
        state.hasNotch = true
        state.notch = CGSize(width: 200, height: 32)
        Player.shared.sample()
        Clips.shared.items = [Clip(text: "A pinned address", pinned: true), Clip(text: "https://example.com/some/page", app: "Safari"), Clip(text: "Copied text that runs over a few lines to see how it wraps", app: "Notes")]
        Shelf.shared.files = [URL(fileURLWithPath: "/System/Applications/Calculator.app"), URL(fileURLWithPath: "/etc/hosts")]
        Machine.shared.battery = 76
        Agents.shared.sample()

        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 760, height: 280), styleMask: .borderless, backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.backgroundColor = .systemTeal
        let view = NSHostingView(rootView: NotchView().background(Color(nsColor: .systemTeal)))
        view.sizingOptions = []
        window.contentView = view
        window.orderFrontRegardless()

        func save(_ name: String) {
            RunLoop.main.run(until: Date().addingTimeInterval(1))
            view.layoutSubtreeIfNeeded()
            guard let picture = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { return }
            view.cacheDisplay(in: view.bounds, to: picture)
            try? picture.representation(using: .png, properties: [:])?.write(to: folder.appendingPathComponent(name + ".png"))
        }

        state.closedWidth = 316
        save("closed")
        state.open = true
        for tab in Tab.allCases {
            state.tab = tab
            save(tab.rawValue)
        }
    }
}
