import NotchBarCore
import SwiftUI

struct HomePage: View {
    @ObservedObject var state = NotchState.shared
    @ObservedObject var player = Player.shared
    @ObservedObject var planner = Planner.shared
    @ObservedObject var weather = Weather.shared

    var body: some View {
        HStack(spacing: 10) {
            music.frame(width: 236)
            VStack(spacing: 10) {
                HStack(spacing: 10) {
                    today
                    weatherCard
                }
                Card { actions }.frame(height: 82)
            }
        }
    }

    private var music: some View {
        ZStack {
            if let cover = player.cover {
                Color.clear.overlay(Image(nsImage: cover).resizable().aspectRatio(contentMode: .fill).blur(radius: 26).opacity(0.5))
                    .clipShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
            }
            Card {
                if let song = player.song {
                    VStack(alignment: .leading, spacing: 8) {
                        HStack(spacing: 10) {
                            Cover(size: 62, radius: 10)
                            VStack(alignment: .leading, spacing: 3) {
                                Text(song.title).font(.system(size: 13, weight: .semibold)).lineLimit(2)
                                Text(song.artist).font(.system(size: 11)).foregroundStyle(.secondary).lineLimit(1)
                            }
                        }
                        .contentShape(Rectangle())
                        .onTapGesture { state.tab = .music }
                        Spacer(minLength: 0)
                        SeekBar()
                        PlayButtons().frame(maxWidth: .infinity)
                    }
                } else if let app = player.blocked {
                    BlockedPlayer(app: app)
                } else {
                    Empty(icon: "music.note", text: "Play something in Spotify\nor Apple Music")
                }
            }
        }
    }

    private var today: some View {
        Card {
            VStack(alignment: .leading, spacing: 5) {
                Text("Today").font(.system(size: 11, weight: .semibold)).foregroundStyle(.secondary)
                let plans = planner.on(Date()).filter { !$0.done }
                if plans.isEmpty {
                    TextField("Write a quick note", text: $planner.note, axis: .vertical).textFieldStyle(.plain).font(.system(size: 12)).lineLimit(3)
                } else {
                    ForEach(plans.prefix(3)) { plan in
                        HStack(spacing: 5) {
                            if plan.timed { Text(plan.date, style: .time).foregroundStyle(.secondary) }
                            Text(plan.text).lineLimit(1)
                        }
                        .font(.system(size: 12))
                    }
                }
            }
        }
        .onTapGesture { if !planner.on(Date()).isEmpty { state.tab = .calendar } }
    }

    private var weatherCard: some View {
        Card {
            if weather.place == nil {
                VStack(alignment: .leading, spacing: 8) {
                    Text("Weather").font(.system(size: 11, weight: .semibold)).foregroundStyle(.secondary)
                    PillButton(title: "Set your city") { state.tab = .settings }
                }
            } else {
                VStack(alignment: .leading, spacing: 3) {
                    HStack(spacing: 7) {
                        Image(systemName: weather.icon).symbolRenderingMode(.multicolor).font(.system(size: 19))
                        Text(weather.degrees.map { "\($0)°" } ?? "–").font(.system(size: 23, weight: .semibold))
                    }
                    Text(weather.words).font(.system(size: 11)).lineLimit(1)
                    Text(weather.range).font(.system(size: 11)).foregroundStyle(.secondary)
                }
            }
        }
        .frame(width: 130)
    }

    private var actions: some View {
        HStack(spacing: 4) {
            RoundButton(icon: "camera.viewfinder", title: "Capture") { Shots.shared.openTool() }
            RoundButton(icon: "text.viewfinder", title: "Copy text") { Shots.shared.copyText() }
            RoundButton(icon: "qrcode", title: "To phone") { Shelf.shared.choose { Shelf.shared.send($0) } }
            RoundButton(icon: "macwindow.on.rectangle", title: "Desktop") { Machine.shared.showDesktop() }
        }
    }
}

struct BlockedPlayer: View {
    var app: Player.App
    var body: some View {
        VStack(spacing: 10) {
            Text("Let NotchBar control \(app.name) to see your music here.").font(.system(size: 12)).multilineTextAlignment(.center)
            PillButton(title: "Open Settings", strong: true) { Machine.openPrivacy("Privacy_Automation") }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

struct MusicPage: View {
    @ObservedObject var player = Player.shared

    var body: some View {
        if let song = player.song {
            HStack(spacing: 18) {
                VStack(alignment: .leading, spacing: 6) {
                    HStack(spacing: 10) {
                        Cover(size: 78, radius: 12).onTapGesture { player.openApp() }
                        VStack(alignment: .leading, spacing: 3) {
                            Text(song.title).font(.system(size: 14, weight: .semibold)).lineLimit(2)
                            Text(song.artist).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1)
                            Text(song.album).font(.system(size: 11)).foregroundStyle(.tertiary).lineLimit(1)
                        }
                    }
                    Spacer(minLength: 0)
                    SeekBar()
                    PlayButtons().frame(maxWidth: .infinity)
                }
                .frame(width: 250)
                words
            }
        } else if let app = player.blocked {
            BlockedPlayer(app: app)
        } else {
            Empty(icon: "music.note", text: "Nothing is playing")
        }
    }

    @ViewBuilder private var words: some View {
        if let lyrics = player.lyrics {
            VStack(spacing: 4) {
                if lyrics.instrumental {
                    Empty(icon: "pianokeys", text: "Instrumental")
                } else if lyrics.timed {
                    TimedLyrics(lines: lyrics.lines)
                } else {
                    ScrollView {
                        Text(lyrics.lines.map(\.text).joined(separator: "\n")).font(.system(size: 13)).lineSpacing(4)
                            .frame(maxWidth: .infinity, alignment: .leading)
                    }
                }
                HStack(spacing: 10) {
                    if lyrics.timed {
                        small("−", "Lyrics later") { player.shift -= 0.5 }
                        Text(player.shift == 0 ? "In time" : String(format: "%+.1f s", player.shift)).frame(width: 46)
                        small("+", "Lyrics earlier") { player.shift += 0.5 }
                    }
                    Spacer()
                    if player.matches.count > 1 {
                        small("Other version \(player.choice + 1)/\(player.matches.count)", "Try other lyrics") {
                            player.choice = (player.choice + 1) % player.matches.count
                        }
                    }
                }
                .font(.system(size: 10)).foregroundStyle(.secondary)
            }
        } else {
            Empty(icon: "quote.bubble", text: player.lyricNote)
        }
    }

    private func small(_ title: String, _ name: String, _ action: @escaping () -> Void) -> some View {
        Button(title, action: action).buttonStyle(.plain).accessibilityLabel(name)
    }
}

/// The current line stays in the middle. A click on a line jumps there.
struct TimedLyrics: View {
    @ObservedObject var player = Player.shared
    var lines: [LyricLine]
    var body: some View {
        TimelineView(.periodic(from: .now, by: 0.25)) { time in
            let current = Lyrics.index(in: lines, at: player.now(time.date) + player.shift) ?? -1
            ScrollViewReader { scroll in
                ScrollView(showsIndicators: false) {
                    VStack(alignment: .leading, spacing: 9) {
                        ForEach(lines.indices, id: \.self) { i in
                            Text(lines[i].text.isEmpty ? "♪" : lines[i].text)
                                .font(.system(size: 15, weight: .semibold))
                                .foregroundStyle(.white.opacity(i == current ? 1 : 0.32))
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .contentShape(Rectangle())
                                .onTapGesture { player.seek(max(0, lines[i].time - player.shift)) }
                                .id(i)
                        }
                    }
                    .padding(.vertical, 60)
                }
                .onAppear { scroll.scrollTo(max(current, 0), anchor: .center) }
                .onChange(of: current) { _, new in
                    withAnimation(.easeInOut(duration: 0.35)) { scroll.scrollTo(max(new, 0), anchor: .center) }
                }
            }
        }
        .mask(LinearGradient(stops: [.init(color: .clear, location: 0), .init(color: .black, location: 0.2), .init(color: .black, location: 0.8), .init(color: .clear, location: 1)], startPoint: .top, endPoint: .bottom))
    }
}

struct FilesPage: View {
    @ObservedObject var shelf = Shelf.shared

    var body: some View {
        if let file = shelf.sending { sending(file) } else { shelfView }
    }

    private var shelfView: some View {
        VStack(spacing: 10) {
            if shelf.files.isEmpty {
                RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(.white.opacity(0.2), style: StrokeStyle(lineWidth: 1.5, dash: [6]))
                    .overlay(Empty(icon: "tray.and.arrow.down", text: "Drag files to the notch to park them here"))
            } else {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 10) { ForEach(shelf.files, id: \.self) { item($0) } }
                }
                .frame(maxHeight: .infinity)
                HStack {
                    Text("Drag out to use. Right-click for more.").font(.system(size: 11)).foregroundStyle(.secondary)
                    Spacer()
                    PillButton(title: "AirDrop all") { shelf.airDrop(shelf.files) }
                    PillButton(title: "Clear") { shelf.clear() }
                }
            }
        }
    }

    private func item(_ url: URL) -> some View {
        VStack(spacing: 6) {
            Image(nsImage: NSWorkspace.shared.icon(forFile: url.path)).resizable().frame(width: 56, height: 56)
            Text(url.lastPathComponent).font(.system(size: 11)).lineLimit(2).multilineTextAlignment(.center).truncationMode(.middle)
        }
        .frame(width: 96, height: 120)
        .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(.white.opacity(0.08)))
        .onDrag { NSItemProvider(contentsOf: url) ?? NSItemProvider() }
        .onTapGesture(count: 2) { NSWorkspace.shared.open(url) }
        .contextMenu {
            Button("Open") { NSWorkspace.shared.open(url) }
            Button("Show in Finder") { NSWorkspace.shared.activateFileViewerSelecting([url]) }
            Button("AirDrop") { shelf.airDrop([url]) }
            Button("Send to phone") { shelf.send(url) }
            Button("Copy path") { Clips.shared.copy(Clip(text: url.path)) }
            Button("Remove from shelf") { shelf.remove(url) }
        }
        .help(url.path)
    }

    private func sending(_ file: URL) -> some View {
        HStack(spacing: 22) {
            Group {
                if let code = shelf.code { Image(nsImage: code).resizable().interpolation(.none) } else { Rectangle().fill(.white.opacity(0.1)) }
            }
            .frame(width: 162, height: 162)
            .clipShape(RoundedRectangle(cornerRadius: 12))
            VStack(alignment: .leading, spacing: 8) {
                Text(file.lastPathComponent).font(.system(size: 15, weight: .semibold)).lineLimit(2)
                Text(shelf.problem.isEmpty ? "Scan with your phone's camera. Both must be on the same Wi-Fi. Sharing stops when you press Done." : shelf.problem)
                    .font(.system(size: 12)).foregroundStyle(.secondary)
                Text(shelf.link).font(.system(size: 11, design: .monospaced)).foregroundStyle(.tertiary).textSelection(.enabled)
                Spacer(minLength: 0)
                PillButton(title: "Done", strong: true) { shelf.stopSending() }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }
}

struct ClipsPage: View {
    @ObservedObject var clips = Clips.shared
    @State private var search = ""

    private var shown: [Clip] {
        search.isEmpty ? clips.items : clips.items.filter { ($0.text ?? $0.files.map(\.lastPathComponent).joined(separator: " ")).localizedCaseInsensitiveContains(search) }
    }

    var body: some View {
        VStack(spacing: 10) {
            HStack {
                TextField("Search what you copied", text: $search).textFieldStyle(.plain).font(.system(size: 12))
                    .padding(.horizontal, 12).padding(.vertical, 6)
                    .background(Capsule().fill(.white.opacity(0.1)))
                PillButton(title: "Clear") { clips.clear() }
            }
            if !clips.on {
                Empty(icon: "pause.circle", text: "Clipboard history is off. Turn it on in Settings.")
            } else if clips.blocked {
                VStack(spacing: 10) {
                    Text("Your Mac asks before apps read the clipboard. Choose Allow for NotchBar to keep a history.")
                        .font(.system(size: 12)).multilineTextAlignment(.center)
                    PillButton(title: "Allow clipboard", strong: true) { clips.askAccess() }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if shown.isEmpty {
                Empty(icon: "doc.on.clipboard", text: search.isEmpty ? "Things you copy show up here" : "Nothing found")
            } else {
                ScrollView(.horizontal, showsIndicators: false) {
                    LazyHStack(spacing: 10) { ForEach(shown) { item($0) } }
                }
                .frame(maxHeight: .infinity)
            }
        }
    }

    private func item(_ clip: Clip) -> some View {
        Button {
            clips.copy(clip)
            NotchWindow.shared.close()
            NotchWindow.shared.say("Copied. Press ⌘V")
        } label: {
            VStack(alignment: .leading, spacing: 6) {
                Group {
                    if let image = clip.image {
                        Image(nsImage: image).resizable().aspectRatio(contentMode: .fit)
                    } else {
                        Text(clip.text.map { String($0.prefix(300)) } ?? clip.files.map(\.lastPathComponent).joined(separator: "\n"))
                            .font(.system(size: 11)).multilineTextAlignment(.leading)
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
                HStack(spacing: 4) {
                    Text(clip.pinned ? "Pinned" : clip.app).lineLimit(1)
                    Spacer(minLength: 0)
                    if clip.pinned { Image(systemName: "pin.fill") }
                }
                .font(.system(size: 9)).foregroundStyle(.secondary)
            }
            .padding(10)
            .frame(width: 142)
            .frame(maxHeight: .infinity)
            .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(.white.opacity(clip.pinned ? 0.15 : 0.08)))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .contextMenu {
            if clip.text != nil { Button(clip.pinned ? "Unpin" : "Pin") { clips.pin(clip) } }
            Button("Delete") { clips.remove(clip) }
        }
    }
}

struct CalendarPage: View {
    @ObservedObject var planner = Planner.shared
    @State private var month = Date()
    @State private var day = Date()
    @State private var text = ""
    @State private var time = Date().addingTimeInterval(3600)
    @State private var timed = false
    private let calendar = Calendar.current

    private var cells: [Date?] {
        guard let start = calendar.dateInterval(of: .month, for: month)?.start, let days = calendar.range(of: .day, in: .month, for: month) else { return [] }
        let gap = (calendar.component(.weekday, from: start) - calendar.firstWeekday + 7) % 7
        return Array(repeating: nil, count: gap) + days.map { calendar.date(byAdding: .day, value: $0 - 1, to: start) }
    }

    private var weekdays: [String] {
        let names = calendar.veryShortStandaloneWeekdaySymbols
        return Array(names[(calendar.firstWeekday - 1)...] + names[..<(calendar.firstWeekday - 1)])
    }

    var body: some View {
        HStack(alignment: .top, spacing: 20) {
            VStack(spacing: 5) {
                HStack {
                    Text(month, format: .dateTime.month(.wide).year()).font(.system(size: 13, weight: .semibold))
                    Spacer()
                    arrow("chevron.left", "Previous month", -1)
                    arrow("chevron.right", "Next month", 1)
                }
                LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 0), count: 7), spacing: 2) {
                    ForEach(0..<7, id: \.self) { Text(weekdays[$0]).font(.system(size: 9)).foregroundStyle(.secondary) }
                    ForEach(Array(cells.enumerated()), id: \.offset) { _, date in cell(date) }
                }
            }
            .frame(width: 236)
            VStack(alignment: .leading, spacing: 7) {
                Text(day, format: .dateTime.weekday(.wide).day().month(.wide)).font(.system(size: 13, weight: .semibold))
                ScrollView {
                    VStack(alignment: .leading, spacing: 6) {
                        ForEach(planner.on(day)) { row($0) }
                        if planner.on(day).isEmpty { Text("No plans").font(.system(size: 12)).foregroundStyle(.secondary) }
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
                HStack(spacing: 8) {
                    TextField("Add a plan", text: $text).textFieldStyle(.plain).font(.system(size: 12)).onSubmit(add)
                    PillButton(title: timed ? "Remind at" : "Remind", strong: timed) { timed.toggle() }
                    if timed { DatePicker("", selection: $time, displayedComponents: .hourAndMinute).labelsHidden().controlSize(.small) }
                    PillButton(title: "Add", action: add)
                }
                .padding(.leading, 12).padding(.trailing, 5).padding(.vertical, 5)
                .background(RoundedRectangle(cornerRadius: 14).fill(.white.opacity(0.1)))
            }
        }
    }

    private func arrow(_ icon: String, _ name: String, _ step: Int) -> some View {
        Button { month = calendar.date(byAdding: .month, value: step, to: month) ?? month } label: {
            Image(systemName: icon).font(.system(size: 11, weight: .semibold)).frame(width: 22, height: 18).contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(name)
    }

    @ViewBuilder private func cell(_ date: Date?) -> some View {
        if let date {
            let chosen = calendar.isDate(date, inSameDayAs: day), today = calendar.isDateInToday(date)
            Button { day = date } label: {
                Text("\(calendar.component(.day, from: date))").font(.system(size: 11, weight: today ? .bold : .regular)).monospacedDigit()
                    .frame(width: 21, height: 21)
                    .background(Circle().fill(.white.opacity(chosen ? 1 : today ? 0.22 : 0)))
                    .foregroundStyle(chosen ? .black : .white)
                    .overlay(alignment: .bottom) {
                        if !planner.on(date).isEmpty { Circle().fill(.orange).frame(width: 4, height: 4) }
                    }
                    .frame(maxWidth: .infinity)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
        } else {
            Color.clear.frame(height: 21)
        }
    }

    private func row(_ plan: Plan) -> some View {
        HStack(spacing: 7) {
            Button { change(plan) { $0.done.toggle() } } label: {
                Image(systemName: plan.done ? "checkmark.circle.fill" : "circle")
            }
            .buttonStyle(.plain)
            if plan.timed { Text(plan.date, style: .time).foregroundStyle(.secondary) }
            Text(plan.text).strikethrough(plan.done).lineLimit(1)
            Spacer(minLength: 0)
            Button { planner.plans.removeAll { $0.id == plan.id } } label: { Image(systemName: "xmark").font(.system(size: 9)).foregroundStyle(.secondary) }
                .buttonStyle(.plain)
                .accessibilityLabel("Delete plan")
        }
        .font(.system(size: 12))
    }

    private func change(_ plan: Plan, _ edit: (inout Plan) -> Void) {
        guard let i = planner.plans.firstIndex(where: { $0.id == plan.id }) else { return }
        edit(&planner.plans[i])
    }

    private func add() {
        let clean = text.trimmingCharacters(in: .whitespaces)
        guard !clean.isEmpty else { return }
        var date = day
        if timed {
            let p = calendar.dateComponents([.hour, .minute], from: time)
            date = calendar.date(bySettingHour: p.hour ?? 9, minute: p.minute ?? 0, second: 0, of: day) ?? day
        }
        planner.plans.append(Plan(date: date, text: clean, timed: timed))
        text = ""
    }
}

struct ControlsPage: View {
    @ObservedObject var machine = Machine.shared
    @ObservedObject var shots = Shots.shared
    @ObservedObject var clips = Clips.shared

    var body: some View {
        VStack(spacing: 14) {
            HStack(spacing: 12) {
                Image(systemName: "speaker.fill")
                Slider(value: Binding(get: { machine.volume }, set: { machine.setVolume($0) }), in: 0...1).disabled(!machine.hasVolume)
                Image(systemName: "speaker.wave.3.fill")
            }
            .font(.system(size: 12))
            HStack {
                RoundButton(icon: "cup.and.saucer.fill", title: "Keep awake", on: machine.awake) { machine.setAwake(!machine.awake) }
                RoundButton(icon: "macwindow.on.rectangle", title: "Show desktop", on: !machine.hidden.isEmpty) { machine.showDesktop() }
                RoundButton(icon: "camera.fill", title: "Copy screenshots", on: shots.on) { shots.on.toggle() }
                RoundButton(icon: "doc.on.clipboard.fill", title: "Clipboard", on: clips.on) { clips.on.toggle() }
            }
            HStack {
                RoundButton(icon: "camera.viewfinder", title: "Capture or record") { shots.openTool() }
                RoundButton(icon: "text.viewfinder", title: "Copy text") { shots.copyText() }
                RoundButton(icon: "qrcode", title: "Send to phone") { Shelf.shared.choose { Shelf.shared.send($0) } }
                RoundButton(icon: "gearshape.fill", title: "Mac settings") {
                    if let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.apple.systempreferences") { NSWorkspace.shared.open(url) }
                }
            }
        }
    }
}

struct FocusPage: View {
    @ObservedObject var focus = Focus.shared

    var body: some View {
        HStack(spacing: 28) {
            TimelineView(.periodic(from: .now, by: 1)) { _ in
                ZStack {
                    Circle().stroke(.white.opacity(0.12), lineWidth: 9)
                    Circle().trim(from: 0, to: focus.active ? 1 - focus.part : 1).stroke(.orange, style: StrokeStyle(lineWidth: 9, lineCap: .round)).rotationEffect(.degrees(-90))
                    Text(Words.clock(focus.active ? focus.left : Double(focus.minutes) * 60)).font(.system(size: 28, weight: .semibold)).monospacedDigit()
                }
                .padding(6)
            }
            .frame(width: 166, height: 166)
            VStack(alignment: .leading, spacing: 12) {
                TextField("What are you working on?", text: $focus.goal).textFieldStyle(.plain).font(.system(size: 15, weight: .semibold))
                if focus.active {
                    HStack {
                        PillButton(title: focus.running ? "Pause" : "Resume", strong: true) { focus.running ? focus.pause() : focus.resume() }
                        PillButton(title: "End") { focus.stop() }
                    }
                } else {
                    HStack {
                        ForEach([15, 25, 45, 60], id: \.self) { m in PillButton(title: Words.span(m), strong: focus.minutes == m) { focus.minutes = m } }
                    }
                    PillButton(title: "Start focus", strong: true) { focus.begin() }
                }
                Text("Today: \(Words.span(focus.total(Date())))").font(.system(size: 12)).foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }
}

struct AgentPage: View {
    @ObservedObject var agents = Agents.shared

    var body: some View {
        if let ask = agents.asks.first {
            VStack(alignment: .leading, spacing: 8) {
                HStack(alignment: .firstTextBaseline, spacing: 8) {
                    Text(ask.summary.headline).font(.system(size: 16, weight: .semibold))
                    Text("Claude Code" + (ask.summary.folder.isEmpty ? "" : " · " + ask.summary.folder)).font(.system(size: 12)).foregroundStyle(.secondary)
                    Spacer()
                    if agents.asks.count > 1 { Text("\(agents.asks.count - 1) more waiting").font(.system(size: 11, weight: .semibold)).foregroundStyle(.orange) }
                }
                ScrollView {
                    Text(ask.summary.detail).font(.system(size: 12, design: .monospaced)).textSelection(.enabled)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                .padding(.horizontal, 10).padding(.vertical, 7)
                .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(.white.opacity(0.1)))
                if !ask.summary.extra.isEmpty { Text(ask.summary.extra).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(2) }
                HStack(spacing: 8) {
                    Spacer()
                    PillButton(title: "Answer in terminal") { agents.answer(ask, nil) }
                    Button { agents.answer(ask, "deny") } label: {
                        Text("Deny").font(.system(size: 12, weight: .semibold)).foregroundStyle(.red)
                            .padding(.horizontal, 14).padding(.vertical, 6).background(Capsule().fill(.white.opacity(0.14)))
                    }
                    .buttonStyle(.plain)
                    PillButton(title: "Allow", strong: true) { agents.answer(ask, "allow") }
                }
            }
        } else {
            VStack(spacing: 10) {
                Empty(icon: "checkmark.shield", text: agents.connected ? "No requests waiting" : "Turn on \"Approve Claude Code here\" in Settings")
            }
        }
    }
}

struct SettingsPage: View {
    @ObservedObject var machine = Machine.shared
    @ObservedObject var shots = Shots.shared
    @ObservedObject var clips = Clips.shared
    @ObservedObject var weather = Weather.shared
    @ObservedObject var agents = Agents.shared
    @State private var city = ""

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 11) {
                line("Open when the Mac starts", "", Binding(get: { machine.atLogin }, set: { machine.setAtLogin($0) }))
                line("Copy screenshots", shots.denied ? "Needs access to the folder where screenshots are saved." : "Every new screenshot is also on the clipboard.", $shots.on)
                if shots.denied { PillButton(title: "Allow folder access") { Machine.openPrivacy("Privacy_FilesAndFolders") } }
                line("Copy them at once", "Skips the picture that floats in the corner first. This changes a Mac setting.",
                     Binding(get: { !shots.preview }, set: { shots.setPreview(!$0) }))
                line("Clipboard history", "Kept in memory only. Passwords from password managers are skipped.", $clips.on)
                line("Approve Claude Code here", agents.note.isEmpty ? "Permission requests drop down from the notch. The terminal asks if you don't answer in 3 minutes." : agents.note,
                     Binding(get: { agents.connected }, set: { agents.connect($0) }))
                HStack {
                    VStack(alignment: .leading, spacing: 2) {
                        Text("Weather city").font(.system(size: 13))
                        Text(weather.problem.isEmpty ? weather.place?.name ?? "Not set" : weather.problem).font(.system(size: 11)).foregroundStyle(.secondary)
                    }
                    Spacer()
                    TextField("City", text: $city).textFieldStyle(.plain).font(.system(size: 12)).frame(width: 130)
                        .padding(.horizontal, 10).padding(.vertical, 5).background(Capsule().fill(.white.opacity(0.1))).onSubmit(find)
                    PillButton(title: "Set", action: find)
                }
                HStack {
                    Text("⌃⌥N opens NotchBar, ⌃⌥V opens the clipboard").font(.system(size: 11)).foregroundStyle(.secondary)
                    Spacer()
                    PillButton(title: "Quit NotchBar") { NSApplication.shared.terminate(nil) }
                }
            }
            .padding(.trailing, 6)
        }
    }

    private func find() {
        let clean = city.trimmingCharacters(in: .whitespaces)
        if !clean.isEmpty { weather.find(clean); city = "" }
    }

    private func line(_ title: String, _ detail: String, _ value: Binding<Bool>) -> some View {
        HStack {
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.system(size: 13))
                if !detail.isEmpty { Text(detail).font(.system(size: 11)).foregroundStyle(.secondary) }
            }
            Spacer()
            Switch(name: title, on: value)
        }
    }
}
