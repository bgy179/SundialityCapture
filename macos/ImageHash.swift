import CoreGraphics
import Foundation
import ImageIO

struct ImageHashMatch {
    let candidate: Int
    let distance: Int
    let tied: Bool
}

enum ImageHash {
    static func match(originals: [Data], candidates: [Data]) throws -> [ImageHashMatch] {
        guard !candidates.isEmpty else { throw ReportError.message("Select at least one screenshot.") }
        let hashes = try candidates.map { try compute($0) }
        return try originals.map { original in
            let hash = try compute(original)
            var best = ImageHashMatch(candidate: -1, distance: 65, tied: false)
            for (index, candidate) in hashes.enumerated() {
                let distance = (hash ^ candidate).nonzeroBitCount
                if distance < best.distance {
                    best = ImageHashMatch(candidate: index, distance: distance, tied: false)
                } else if distance == best.distance {
                    best = ImageHashMatch(candidate: best.candidate, distance: best.distance, tied: true)
                }
            }
            return best
        }
    }

    private static func compute(_ data: Data) throws -> UInt64 {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil),
              let image = CGImageSourceCreateImageAtIndex(source, 0, nil) else {
            throw ReportError.message("Could not decode an image for local matching.")
        }
        var pixels = [UInt8](repeating: 0, count: 9 * 8 * 4)
        let rendered = pixels.withUnsafeMutableBytes { bytes -> Bool in
            guard let context = CGContext(data: bytes.baseAddress, width: 9, height: 8, bitsPerComponent: 8,
                                          bytesPerRow: 9 * 4, space: CGColorSpaceCreateDeviceRGB(),
                                          bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue |
                                              CGBitmapInfo.byteOrder32Big.rawValue) else { return false }
            context.setFillColor(CGColor(gray: 1, alpha: 1))
            context.fill(CGRect(x: 0, y: 0, width: 9, height: 8))
            context.interpolationQuality = .high
            context.draw(image, in: CGRect(x: 0, y: 0, width: 9, height: 8))
            return true
        }
        guard rendered else { throw ReportError.message("Could not render an image for local matching.") }
        func brightness(_ offset: Int) -> Int {
            299 * Int(pixels[offset]) + 587 * Int(pixels[offset + 1]) + 114 * Int(pixels[offset + 2])
        }
        var hash: UInt64 = 0
        for y in 0..<8 {
            for x in 0..<8 {
                let offset = (y * 9 + x) * 4
                hash = (hash << 1) | (brightness(offset) > brightness(offset + 4) ? 1 : 0)
            }
        }
        return hash
    }
}
