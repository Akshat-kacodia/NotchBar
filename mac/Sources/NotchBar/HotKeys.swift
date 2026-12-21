import Carbon.HIToolbox

/// Control-Option-N opens the notch, Control-Option-V opens the clipboard.
/// This older system call needs no permission, unlike watching the keyboard.
@MainActor
final class HotKeys {
    private static var action: (@MainActor (UInt32) -> Void)?

    init(_ action: @escaping @MainActor (UInt32) -> Void) {
        HotKeys.action = action
        var kind = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, _ in
            var key = EventHotKeyID()
            GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil,
                              MemoryLayout<EventHotKeyID>.size, nil, &key)
            let id = key.id
            MainActor.assumeIsolated { HotKeys.action?(id) }
            return noErr
        }, 1, &kind, nil, nil)
        for (id, code) in [(UInt32(1), kVK_ANSI_N), (UInt32(2), kVK_ANSI_V)] {
            var ref: EventHotKeyRef?
            RegisterEventHotKey(UInt32(code), UInt32(controlKey | optionKey), EventHotKeyID(signature: OSType(0x4E424152), id: id),
                                GetApplicationEventTarget(), 0, &ref)
        }
    }
}
