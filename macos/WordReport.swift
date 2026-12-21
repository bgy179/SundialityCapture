import Darwin
import Foundation
import ImageIO

enum WordReport {
    static func save(text: String, images: [URL], to destination: URL) throws {
        guard !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            throw ReportError.message("There is no report text to save.")
        }
        let parent = destination.deletingLastPathComponent()
        let work = parent.appendingPathComponent(".sundiality-" + UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: work, withIntermediateDirectories: false,
                                                attributes: [.posixPermissions: 0o700])
        var failure: Error?
        do {
            try create(text: text, images: images, work: work, destination: destination)
        } catch {
            failure = error
        }
        do {
            try FileManager.default.removeItem(at: work)
        } catch {
            let original = failure.map { "\($0.localizedDescription)\n" } ?? ""
            throw ReportError.message(original + "Could not remove temporary report files at \(work.path): \(error.localizedDescription)")
        }
        if let failure = failure { throw failure }
    }

    private static func create(text: String, images: [URL], work: URL, destination: URL) throws {
        let fm = FileManager.default
        let rels = work.appendingPathComponent("_rels", isDirectory: true)
        let word = work.appendingPathComponent("word", isDirectory: true)
        let wordRels = word.appendingPathComponent("_rels", isDirectory: true)
        let media = word.appendingPathComponent("media", isDirectory: true)
        for folder in [rels, word, wordRels, media] {
            try fm.createDirectory(at: folder, withIntermediateDirectories: false)
        }
        try write("""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Default Extension="png" ContentType="image/png"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>
        """, to: work.appendingPathComponent("[Content_Types].xml"))
        try write("""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>
        """, to: rels.appendingPathComponent(".rels"))

        var body = ""
        let normalized = text.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n")
        for line in normalized.components(separatedBy: "\n") {
            body += "<w:p><w:r><w:t xml:space=\"preserve\">\(try escape(line))</w:t></w:r></w:p>"
        }
        var relationships = ""
        for (index, imageURL) in images.enumerated() {
            let data = try Data(contentsOf: imageURL)
            guard let source = CGImageSourceCreateWithData(data as CFData, nil),
                  CGImageSourceGetType(source) as String? == "public.png",
                  let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
                  let width = properties[kCGImagePropertyPixelWidth] as? Int,
                  let height = properties[kCGImagePropertyPixelHeight] as? Int,
                  width > 0, height > 0 else {
                throw ReportError.message("Could not read PNG image: \(imageURL.lastPathComponent)")
            }
            let number = index + 1
            try data.write(to: media.appendingPathComponent("image\(number).png"))
            let scale = min(1.0, 6.5 * 914400.0 / (Double(width) * 9525.0),
                            8.5 * 914400.0 / (Double(height) * 9525.0))
            let cx = max(1, Int((Double(width) * 9525.0 * scale).rounded()))
            let cy = max(1, Int((Double(height) * 9525.0 * scale).rounded()))
            body += "<w:p><w:r><w:t>Image \(number)</w:t></w:r></w:p>"
            body += """
            <w:p><w:r><w:drawing><wp:inline><wp:extent cx="\(cx)" cy="\(cy)"/><wp:docPr id="\(number)" name="Image \(number)"/><a:graphic><a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/picture"><pic:pic><pic:nvPicPr><pic:cNvPr id="\(number)" name="image\(number).png"/><pic:cNvPicPr/></pic:nvPicPr><pic:blipFill><a:blip r:embed="rId\(number)"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill><pic:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="\(cx)" cy="\(cy)"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></pic:spPr></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>
            """
            relationships += "<Relationship Id=\"rId\(number)\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/image\(number).png\"/>"
        }
        try write("""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture"><w:body>\(body)<w:sectPr><w:pgSz w:w="12240" w:h="15840"/><w:pgMar w:top="1440" w:right="1440" w:bottom="1440" w:left="1440" w:header="720" w:footer="720" w:gutter="0"/></w:sectPr></w:body></w:document>
        """, to: word.appendingPathComponent("document.xml"))
        try write("""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">\(relationships)</Relationships>
        """, to: wordRels.appendingPathComponent("document.xml.rels"))

        let archive = work.appendingPathComponent("report.docx")
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/zip")
        process.currentDirectoryURL = work
        process.arguments = ["-q", "-r", "-X", archive.path, "[Content_Types].xml", "_rels", "word"]
        try process.run()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else {
            throw ReportError.message("Could not create Word archive (zip exit \(process.terminationStatus)).")
        }
        guard rename(archive.path, destination.path) == 0 else {
            throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
        }
    }

    private static func write(_ text: String, to url: URL) throws {
        try text.write(to: url, atomically: false, encoding: .utf8)
    }

    private static func escape(_ text: String) throws -> String {
        for scalar in text.unicodeScalars {
            let value = scalar.value
            guard value == 0x9 || value == 0xA || value == 0xD ||
                    (0x20...0xD7FF).contains(value) || (0xE000...0xFFFD).contains(value) ||
                    (0x10000...0x10FFFF).contains(value) else {
                throw ReportError.message("Report text contains a character that cannot be saved in Word.")
            }
        }
        return text.replacingOccurrences(of: "&", with: "&amp;")
            .replacingOccurrences(of: "<", with: "&lt;")
            .replacingOccurrences(of: ">", with: "&gt;")
    }
}
