import XCTest
@testable import NotchBarCore

final class CoreTests: XCTestCase {
    func testLyricTimes() {
        let lines = Lyrics.parse("[ar:x]\n[00:12.50] second\n[00:01.2][01:00.00]chorus\nplain\r\n[02:03]<00:01.00> word\r\n")
        XCTAssertEqual(lines.map(\.time), [1.2, 12.5, 60, 123])
        XCTAssertEqual(lines.map(\.text), ["chorus", "second", "chorus", "word"])
        XCTAssertNil(Lyrics.index(in: lines, at: 0.5))
        XCTAssertEqual(Lyrics.index(in: lines, at: 13), 1)
    }

    func testTitles() {
        XCTAssertEqual(Lyrics.coreTitle("Song Name - 2011 Remaster"), "Song Name")
        XCTAssertEqual(Lyrics.coreTitle("Song Name (feat. Someone)"), "Song Name")
        XCTAssertEqual(Lyrics.coreTitle("Song - Radio Edit"), "Song")
        XCTAssertEqual(Lyrics.coreTitle("Live Forever"), "Live Forever")
        XCTAssertEqual(Lyrics.firstArtist("One, Two"), "One")
        XCTAssertEqual(Lyrics.firstArtist("Simon & Garfunkel"), "Simon & Garfunkel")
    }

    func testMatching() {
        func rate(_ track: String, _ artist: String, _ length: Double) -> Double? {
            Lyrics.rate(track: track, artist: artist, duration: length, timed: true, title: "Song Name", artist: "Band", seconds: 200)
        }
        XCTAssertNotNil(rate("Song Name", "Band", 201))
        XCTAssertNil(rate("Another", "Band", 200))
        XCTAssertNil(rate("Song Name", "Other", 260))
        XCTAssertNotNil(rate("Song Name", "Other", 200))
        XCTAssertGreaterThan(rate("Song Name", "Band", 201)!, rate("Song Name", "Band", 260)!)
    }

    func testRanges() {
        XCTAssertEqual(HTTP.slice(nil, size: 100), .whole)
        XCTAssertEqual(HTTP.slice("bytes=0-9", size: 100), .part(0, 9))
        XCTAssertEqual(HTTP.slice("bytes=10-", size: 100), .part(10, 99))
        XCTAssertEqual(HTTP.slice("bytes=-5", size: 100), .part(95, 99))
        XCTAssertEqual(HTTP.slice("bytes=0-500", size: 100), .part(0, 99))
        XCTAssertEqual(HTTP.slice("bytes=100-", size: 100), .impossible)
        XCTAssertEqual(HTTP.slice("bytes=1-2,4-5", size: 100), .whole)
        XCTAssertEqual(HTTP.slice("bytes=0-", size: 0), .impossible)
    }

    func testRequests() {
        XCTAssertEqual(HTTP.parse("GET /abc?x=1 HTTP/1.1\r\nHost: a\r\nRange: bytes=5-\r\n\r\n"), HTTP.Request(method: "GET", path: "/abc", range: "bytes=5-"))
        XCTAssertNil(HTTP.parse("nonsense\r\n\r\n"))
        XCTAssertEqual(HTTP.headerName("a é.mp4"), "a%20%C3%A9.mp4")
    }

    func testText() {
        XCTAssertEqual(Words.clock(187.9), "3:07")
        XCTAssertEqual(Words.clock(3729), "1:02:09")
        XCTAssertEqual(Words.span(75), "1h 15m")
        XCTAssertEqual(Words.appleScript("a\"b\\c"), "\"a\\\"b\\\\c\"")
    }
}

final class AgentTests: XCTestCase {
    func testDescribe() {
        let bash = AgentRequest.describe(["hook_event_name": "PermissionRequest", "cwd": "/Users/me/topbar", "tool_name": "Bash",
                                          "tool_input": ["command": "rm -rf node_modules", "description": "Remove deps"]])
        XCTAssertEqual(bash, AgentSummary(headline: "Run a command", detail: "rm -rf node_modules", extra: "Remove deps", folder: "topbar"))
        let mcp = AgentRequest.describe(["hook_event_name": "PermissionRequest", "tool_name": "mcp__github__create_issue", "tool_input": ["title": "x"]])
        XCTAssertEqual(mcp?.headline, "Use create_issue from github")
        XCTAssertEqual(mcp?.detail, "{\"title\":\"x\"}")
        XCTAssertNil(AgentRequest.describe(["hook_event_name": "Stop"]))
    }

    func testDecision() {
        XCTAssertNil(AgentRequest.decision(nil))
        XCTAssertTrue(AgentRequest.decision("allow")!.contains("\"behavior\":\"allow\""))
        XCTAssertTrue(AgentRequest.decision("deny")!.contains("\"message\""))
    }

    func testSettings() throws {
        let old = Data("{\"model\":\"opus\",\"hooks\":{\"Stop\":[{\"hooks\":[{\"type\":\"command\",\"command\":\"echo ✓\"}]}]}}".utf8)
        let cmd = "\"/Users/me/Library/Application Support/NotchBar/claude-hook.sh\""
        let on = try ClaudeHook.update(old, command: cmd, timeout: 210)
        XCTAssertTrue(ClaudeHook.isConnected(on))
        let twice = try ClaudeHook.update(on, command: cmd, timeout: 210)
        XCTAssertEqual(on, twice)
        let off = try ClaudeHook.update(twice, command: nil, timeout: 210)
        XCTAssertFalse(ClaudeHook.isConnected(off))
        let root = try JSONSerialization.jsonObject(with: off) as! [String: Any]
        XCTAssertEqual(root["model"] as? String, "opus")
        XCTAssertNotNil((root["hooks"] as? [String: Any])?["Stop"])
        XCTAssertNil((root["hooks"] as? [String: Any])?["PermissionRequest"])
        XCTAssertThrowsError(try ClaudeHook.update(Data("{ broken".utf8), command: cmd, timeout: 1))
        XCTAssertTrue(ClaudeHook.isConnected(try ClaudeHook.update(nil, command: cmd, timeout: 1)))
    }

    func testPhoneSeal() {
        // The same values come from the Windows code and a reference written in Python.
        let seal = PhoneSeal(key: Data((0..<32).map { UInt8($0) }))
        let hex = { (d: Data) in d.map { String(format: "%02x", $0) }.joined() }
        XCTAssertEqual(hex(seal.seal(item: 0, piece: 0, last: true, Data("hello NotchBar".utf8))),
                       "c0e17dbda12b3c9fe1acd007aee4278e01a9fd90affb820639b7e25f4777914e7a0b0cddf5895e3bc0c1447ba0e1")
        XCTAssertEqual(hex(seal.seal(item: PhoneSeal.listItem, piece: 3, last: false, Data(repeating: 120, count: 20))),
                       "c5f319c19a7f5e23dda6ea55061f678017fdab8d8c6fc2019f3a9295ca802a916843174fdc85cec45948c8f96df46356639ae94a")
        XCTAssertEqual(seal.seal(item: 1, piece: 0, last: true, Data()).count, 32)
        XCTAssertEqual(PhoneSeal.pieces(0), 1)
        XCTAssertEqual(PhoneSeal.pieces(1_048_576), 1)
        XCTAssertEqual(PhoneSeal.pieces(1_048_577), 2)
        XCTAssertEqual(PhoneSeal.linkKey(Data(repeating: 255, count: 32)).count, 43)
        XCTAssertFalse(PhoneSeal.page.contains("\""))
    }
}
