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
