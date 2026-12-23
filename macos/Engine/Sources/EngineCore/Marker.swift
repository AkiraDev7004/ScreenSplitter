// ScreenSplitter engine - identification pattern.
// Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
// ScreenCaptureKit is known to deliver the picture of the wrong display when
// several virtual displays exist (developer.apple.com/forums/thread/786829).
// Every virtual display therefore shows a short black/white bar code with its
// number at startup, and each capture stream is matched by what it really shows.

public enum Marker {
    /// white, black, 4 data bits (most significant first), parity, black, white
    public static let cells = 9

    public static func encode(_ index: Int) -> [Bool] {
        let bits = (0..<4).map { index >> (3 - $0) & 1 == 1 }
        // Even parity plus one: an all black or all white picture is never valid.
        let parity = bits.filter { $0 }.count % 2 == 0
        return [true, false] + bits + [parity, false, true]
    }

    /// - Parameter luminance: brightness 0...255 of every cell, left to right
    public static func decode(_ luminance: [Int]) -> Int? {
        guard luminance.count == cells, let low = luminance.min(), let high = luminance.max(), high - low >= 90 else { return nil }
        let threshold = (low + high) / 2
        let bits = luminance.map { $0 > threshold }
        let index = bits[2..<6].reduce(0) { $0 << 1 | ($1 ? 1 : 0) }
        return bits == encode(index) ? index : nil
    }

    public enum Match: Equatable {
        /// assignment[stream] = monitor index
        case assignment([Int])
        /// Two streams show the same display: the capture has to be set up again.
        case confused
    }

    /// - Parameter seen: decoded number per stream, nil if unreadable
    public static func match(_ seen: [Int?]) -> Match {
        let known = seen.compactMap { $0 }
        guard Set(known).count == known.count, known.allSatisfy({ seen.indices.contains($0) }) else { return .confused }
        // Unreadable streams get their own number if it is free, otherwise the remaining ones.
        var free = Set(seen.indices).subtracting(known)
        var result = seen
        for i in seen.indices where result[i] == nil && free.contains(i) { result[i] = i; free.remove(i) }
        for i in seen.indices where result[i] == nil { let n = free.min()!; result[i] = n; free.remove(n) }
        return .assignment(result.map { $0! })
    }
}
