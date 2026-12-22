import AppKit
import SwiftUI

enum Tab: String, CaseIterable {
    case home, music, files, clipboard, calendar, controls, focus, settings, agent

    var icon: String {
        switch self {
        case .home: return "house.fill"
        case .music: return "music.note"
        case .files: return "tray.full.fill"
        case .clipboard: return "doc.on.clipboard.fill"
        case .calendar: return "calendar"
        case .controls: return "slider.horizontal.3"
        case .focus: return "timer"
        case .settings: return "gearshape.fill"
        case .agent: return "checkmark.shield.fill"
        }
    }

    var name: String { rawValue.capitalized }
}

/// What the notch is showing right now.
@MainActor
final class NotchState: ObservableObject {
    static let shared = NotchState()
    @Published var open = false
    @Published var tab = Tab.home
    @Published var message: String?
    @Published var hasNotch = false
    @Published var notch = CGSize(width: 110, height: 24)
    @Published var closedWidth: CGFloat = 110
    /// Wide enough that the tabs never slide under the camera, whose size depends on the display scaling.
    var openWidth: CGFloat { hasNotch ? max(660, notch.width + 510) : 660 }
    static let content: CGFloat = 206
    var openSize: CGSize { CGSize(width: openWidth, height: max(notch.height, 30) + NotchState.content) }
}

final class NotchPanel: NSPanel {
    override var canBecomeKey: Bool { true }
    // Windows are normally pushed below the menu bar.
    override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect { frameRect }
}

@MainActor
final class NotchWindow: NSObject, NSWindowDelegate {
    static let shared = NotchWindow()
    private let state = NotchState.shared
    private let panel = NotchPanel(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
    private var held = false            // opened from the keyboard or menu, so the mouse does not close it
    private var outside = 0
    private var inside = 0
    private var lastDrag = NSPasteboard(name: .drag).changeCount
    private var messageNumber = 0
    private var closing = 0

    func start() {
        panel.isFloatingPanel = true
        panel.level = NSWindow.Level(rawValue: NSWindow.Level.mainMenu.rawValue + 3)
        panel.collectionBehavior = [.canJoinAllSpaces, .stationary, .fullScreenAuxiliary, .ignoresCycle]
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.hidesOnDeactivate = false
        panel.becomesKeyOnlyIfNeeded = true
        panel.isReleasedWhenClosed = false
        panel.delegate = self
        let view = NSHostingView(rootView: NotchView())
        view.sizingOptions = []          // the window decides its own size
        panel.contentView = view
        layout()
        panel.orderFrontRegardless()
        NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { _ in
            MainActor.assumeIsolated { NotchWindow.shared.layout() }
        }
        NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            if event.keyCode == 53 {     // Escape
                MainActor.assumeIsolated { NotchWindow.shared.close() }
                return nil
            }
            return event
        }
        // Asking where the pointer is needs no permission.
        every(0.08) { [weak self] in self?.follow() }
        every(1) { [weak self] in self?.fitClosed() }
    }

    /// The screen with the notch, otherwise the main one.
    private var screen: NSScreen? { NSScreen.screens.first { $0.safeAreaInsets.top > 0 } ?? NSScreen.screens.first }

    func layout() {
        guard let screen else { return }
        if screen.safeAreaInsets.top > 0, let left = screen.auxiliaryTopLeftArea, let right = screen.auxiliaryTopRightArea {
            state.hasNotch = true
            state.notch = CGSize(width: right.minX - left.maxX, height: screen.safeAreaInsets.top)
        } else {
            state.hasNotch = false
            let bar = screen.frame.maxY - screen.visibleFrame.maxY
            state.notch = CGSize(width: 110, height: min(max(bar, 24), 40))
        }
        fitClosed()
        place()
    }

    /// The pill grows sideways when it has something to show.
    private func fitClosed() {
        var width = state.notch.width
        if state.message != nil {
            width = state.hasNotch ? state.notch.width + 340 : 380
        } else if Focus.shared.running || Player.shared.song?.playing == true {
            width = state.hasNotch ? state.notch.width + 116 : 230
        }
        guard width != state.closedWidth else { return }
        withAnimation(.spring(response: 0.35, dampingFraction: 0.8)) { state.closedWidth = width }
        if !state.open { place() }
    }

    private func place() {
        guard let screen else { return }
        let size = state.open ? state.openSize : CGSize(width: state.closedWidth, height: state.notch.height)
        let frame = NSRect(x: screen.frame.midX - size.width / 2, y: screen.frame.maxY - size.height, width: size.width, height: size.height)
        if panel.frame != frame { panel.setFrame(frame, display: true) }
    }

    private func follow() {
        let mouse = NSEvent.mouseLocation
        let pressed = NSEvent.pressedMouseButtons & 1 != 0
        if !state.open {
            let drags = NSPasteboard(name: .drag).changeCount
            guard panel.frame.insetBy(dx: 0, dy: -2).contains(mouse) else {
                inside = 0
                if !pressed { lastDrag = drags }
                return
            }
            // A pressed button means a menu or a text selection, unless something is being dragged.
            let dragging = pressed && drags != lastDrag
            if pressed && !dragging { return }
            inside += 1
            if inside >= 2 {
                lastDrag = drags
                show(dragging ? .files : nil, held: false)
            }
            return
        }
        if held || pressed || typing || Agents.shared.waiting || panel.frame.insetBy(dx: -14, dy: -14).contains(mouse) { outside = 0; return }
        outside += 1
        if outside >= 4 { close() }
    }

    private var typing: Bool { panel.isKeyWindow && panel.firstResponder is NSTextView }

    func toggle(_ tab: Tab) {
        if state.open && state.tab == tab { close() } else { show(tab) }
    }

    func show(_ tab: Tab?, held: Bool = true) {
        closing += 1
        self.held = held
        outside = 0
        if let tab { state.tab = tab } else if state.tab == .settings || (state.tab == .music && Player.shared.song == nil) || (state.tab == .agent && Agents.shared.asks.isEmpty) { state.tab = .home }
        Machine.shared.refresh()
        Player.shared.refresh()
        if !state.open {
            // The window grows first, then its contents spread into it.
            let size = state.openSize
            if let screen {
                panel.setFrame(NSRect(x: screen.frame.midX - size.width / 2, y: screen.frame.maxY - size.height, width: size.width, height: size.height), display: true)
            }
            withAnimation(.spring(response: 0.38, dampingFraction: 0.82)) { state.open = true }
        }
        if held { panel.makeKeyAndOrderFront(nil) }
    }

    func close() {
        guard state.open else { return }
        held = false
        inside = 0
        panel.makeFirstResponder(nil)
        withAnimation(.spring(response: 0.3, dampingFraction: 0.95)) { state.open = false }
        closing += 1
        let mine = closing
        after(0.32) { [weak self] in
            guard let self, self.closing == mine else { return }
            self.place()
        }
    }

    /// Clicking somewhere else closes a notch that was opened from the keyboard.
    func windowDidResignKey(_ notification: Notification) {
        if held { close() }
    }

    /// A short note in the closed pill.
    func say(_ text: String, for seconds: Double = 2.5) {
        messageNumber += 1
        let mine = messageNumber
        state.message = text
        fitClosed()
        after(seconds) { [weak self] in
            guard let self, self.messageNumber == mine else { return }
            self.state.message = nil
            self.fitClosed()
        }
    }
}
