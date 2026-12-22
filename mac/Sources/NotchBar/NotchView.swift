import NotchBarCore
import SwiftUI
import UniformTypeIdentifiers

/// The black shape itself: a pill when closed, a panel when open.
struct NotchView: View {
    @ObservedObject var state = NotchState.shared
    @ObservedObject var player = Player.shared
    @ObservedObject var focus = Focus.shared

    var body: some View {
        let open = state.open
        let size = open ? state.openSize : CGSize(width: state.closedWidth, height: state.notch.height)
        let shape = UnevenRoundedRectangle(bottomLeadingRadius: open ? 26 : 11, bottomTrailingRadius: open ? 26 : 11, style: .continuous)
        ZStack(alignment: .top) {
            shape.fill(.black)
            if open {
                VStack(spacing: 0) {
                    TabRow().frame(height: max(state.notch.height, 30))
                    page.padding(.horizontal, 18).padding(.top, 8).padding(.bottom, 16)
                        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
                }
                .transition(.opacity.combined(with: .scale(scale: 0.94, anchor: .top)))
            } else {
                pill.transition(.opacity)
            }
        }
        .frame(width: size.width, height: size.height)
        .clipShape(shape)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .foregroundStyle(.white)
        .tint(.white)
        .environment(\.colorScheme, .dark)
        .onDrop(of: [.fileURL], isTargeted: nil) { providers in
            for provider in providers {
                _ = provider.loadObject(ofClass: URL.self) { url, _ in
                    guard let url else { return }
                    Task { @MainActor in Shelf.shared.add([url]) }
                }
            }
            state.tab = .files
            return true
        }
    }

    @ViewBuilder private var page: some View {
        switch state.tab {
        case .home: HomePage()
        case .music: MusicPage()
        case .files: FilesPage()
        case .clipboard: ClipsPage()
        case .calendar: CalendarPage()
        case .controls: ControlsPage()
        case .focus: FocusPage()
        case .settings: SettingsPage()
        case .agent: AgentPage()
        }
    }

    /// Left and right of the camera on a Mac with a notch.
    private var pill: some View {
        HStack(spacing: 8) {
            if let message = state.message {
                Text(message).font(.system(size: 12, weight: .medium)).lineLimit(1)
                    .frame(maxWidth: state.hasNotch ? 150 : .infinity, alignment: state.hasNotch ? .leading : .center)
                if state.hasNotch { Spacer(minLength: 0) }
            } else if focus.running {
                Image(systemName: "timer").font(.system(size: 12))
                Spacer(minLength: 0)
                TimelineView(.periodic(from: .now, by: 1)) { _ in
                    Text(Words.clock(focus.left)).font(.system(size: 12, weight: .semibold)).monospacedDigit()
                }
            } else if let song = player.song, song.playing {
                Cover(size: state.notch.height - 10, radius: 5)
                if !state.hasNotch { Text(song.title).font(.system(size: 11, weight: .medium)).lineLimit(1) }
                Spacer(minLength: 0)
                Bars()
            }
        }
        .padding(.horizontal, 12)
        .frame(height: state.notch.height)
    }
}

struct TabRow: View {
    @ObservedObject var state = NotchState.shared
    @ObservedObject var player = Player.shared
    @ObservedObject var machine = Machine.shared

    private var tabs: [Tab] { [.home] + (player.song == nil && player.blocked == nil ? [] : [.music]) + [.files, .clipboard, .calendar, .controls, .focus] }

    var body: some View {
        HStack(spacing: 2) {
            ForEach(tabs, id: \.self) { button($0) }
            Spacer(minLength: 0)
            if let battery = machine.battery {
                HStack(spacing: 4) {
                    Text("\(battery)%").font(.system(size: 11, weight: .medium)).monospacedDigit()
                    Image(systemName: machine.charging ? "battery.100.bolt" : "battery.\(battery > 87 ? 100 : battery > 62 ? 75 : battery > 37 ? 50 : battery > 12 ? 25 : 0)")
                        .font(.system(size: 13))
                }
                .foregroundStyle(battery <= 15 && !machine.charging ? Color.red : Color.secondary)
                .padding(.trailing, 6)
            }
            button(.settings)
        }
        .padding(.horizontal, 14)
    }

    private func button(_ tab: Tab) -> some View {
        Button { state.tab = tab } label: {
            Image(systemName: tab.icon).symbolRenderingMode(.monochrome).font(.system(size: 12, weight: .medium))
                .opacity(state.tab == tab ? 1 : 0.55)
                .frame(width: 30, height: 24)
                .background(Capsule().fill(.white.opacity(state.tab == tab ? 0.18 : 0)))
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .help(tab.name)
        .accessibilityLabel(tab.name)
    }
}

// MARK: Shared pieces

struct Card<Content: View>: View {
    @ViewBuilder var content: Content
    var body: some View {
        content.padding(12)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(.white.opacity(0.08)))
    }
}

struct RoundButton: View {
    var icon: String
    var title: String
    var on = false
    var action: () -> Void
    var body: some View {
        Button(action: action) {
            VStack(spacing: 5) {
                Image(systemName: icon).font(.system(size: 15, weight: .medium))
                    .frame(width: 38, height: 38)
                    .background(Circle().fill(on ? AnyShapeStyle(.white) : AnyShapeStyle(.white.opacity(0.12))))
                    .foregroundStyle(on ? .black : .white)
                Text(title).font(.system(size: 10)).foregroundStyle(.secondary).lineLimit(1)
            }
            .frame(maxWidth: .infinity)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}

struct PillButton: View {
    var title: String
    var strong = false
    var action: () -> Void
    var body: some View {
        Button(action: action) {
            Text(title).font(.system(size: 11, weight: .semibold))
                .padding(.horizontal, 12).padding(.vertical, 6)
                .background(Capsule().fill(.white.opacity(strong ? 1 : 0.14)))
                .foregroundStyle(strong ? .black : .white)
        }
        .buttonStyle(.plain)
    }
}

/// The Mac greys out its own switches while another app is in front, so on and off look alike.
struct Switch: View {
    var name: String
    @Binding var on: Bool
    var body: some View {
        Button { on.toggle() } label: {
            Capsule().fill(on ? Color.green : Color.white.opacity(0.22)).frame(width: 36, height: 21)
                .overlay(alignment: on ? .trailing : .leading) { Circle().fill(.white).padding(2) }
                .animation(.easeOut(duration: 0.15), value: on)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(name)
        .accessibilityValue(on ? "On" : "Off")
    }
}

struct Empty: View {
    var icon: String
    var text: String
    var body: some View {
        VStack(spacing: 8) {
            Image(systemName: icon).font(.system(size: 24)).foregroundStyle(.tertiary)
            Text(text).font(.system(size: 12)).foregroundStyle(.secondary).multilineTextAlignment(.center)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

struct Cover: View {
    @ObservedObject var player = Player.shared
    var size: CGFloat
    var radius: CGFloat
    var body: some View {
        ZStack {
            if let cover = player.cover {
                Image(nsImage: cover).resizable().interpolation(.high).aspectRatio(contentMode: .fill)
            } else {
                Rectangle().fill(.white.opacity(0.14))
                Image(systemName: "music.note").font(.system(size: size * 0.4)).foregroundStyle(.secondary)
            }
        }
        .frame(width: size, height: size)
        .clipShape(RoundedRectangle(cornerRadius: radius, style: .continuous))
    }
}

/// Little moving sound bars.
struct Bars: View {
    var body: some View {
        TimelineView(.animation(minimumInterval: 0.1)) { line in
            let t = line.date.timeIntervalSinceReferenceDate
            HStack(spacing: 2) {
                ForEach(0..<4, id: \.self) { i in
                    Capsule().frame(width: 2.5, height: 4 + 9 * abs(sin(t * (2.1 + Double(i) * 0.6) + Double(i))))
                }
            }
            .frame(height: 14)
        }
        .accessibilityHidden(true)
    }
}

struct PlayButtons: View {
    @ObservedObject var player = Player.shared
    var body: some View {
        HStack(spacing: 18) {
            button("backward.fill", "Previous", 14) { player.previous() }
            button(player.song?.playing == true ? "pause.fill" : "play.fill", "Play or pause", 20) { player.playPause() }
            button("forward.fill", "Next", 14) { player.next() }
        }
    }

    private func button(_ icon: String, _ name: String, _ size: CGFloat, _ action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: icon).font(.system(size: size)).frame(width: 28, height: 28).contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(name)
    }
}

struct SeekBar: View {
    @ObservedObject var player = Player.shared
    @State private var drag: Double?
    var body: some View {
        TimelineView(.periodic(from: .now, by: 0.5)) { line in
            let length = max(player.song?.length ?? 0, 1)
            let at = drag ?? player.now(line.date)
            HStack(spacing: 8) {
                Text(Words.clock(at))
                GeometryReader { box in
                    ZStack(alignment: .leading) {
                        Capsule().fill(.white.opacity(0.2))
                        Capsule().fill(.white).frame(width: box.size.width * min(at / length, 1))
                    }
                    .frame(height: 4)
                    .frame(maxHeight: .infinity)
                    .contentShape(Rectangle())
                    .gesture(DragGesture(minimumDistance: 0)
                        .onChanged { drag = min(max($0.location.x / box.size.width, 0), 1) * length }
                        .onEnded { _ in
                            if let drag { player.seek(drag) }
                            drag = nil
                        })
                }
                .frame(height: 14)
                Text(Words.clock(length))
            }
            .font(.system(size: 10)).monospacedDigit().foregroundStyle(.secondary)
        }
    }
}
