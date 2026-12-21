import AppKit
import Darwin
import Foundation

struct DocxPicture: Identifiable {
    let id: Int
    let part: String
    let partIndex: Int
    let data: Data
}

struct DocxPictureSwap {
    private static let drawing = "http://schemas.openxmlformats.org/drawingml/2006/main"
    private static let officeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
    private static let packageRel = "http://schemas.openxmlformats.org/package/2006/relationships"
    private static let typesNamespace = "http://schemas.openxmlformats.org/package/2006/content-types"
    private let template: Data
    let pictures: [DocxPicture]

    static func load(_ url: URL) throws -> DocxPictureSwap {
        guard url.pathExtension.lowercased() == "docx" else {
            throw ReportError.message("Choose a .docx template for image replacement.")
        }
        let size = try url.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
        guard size > 0, size <= 100 * 1024 * 1024 else {
            throw ReportError.message("The template must be between 1 byte and 100 MiB.")
        }
        let data = try Data(contentsOf: url)
        guard !data.isEmpty, data.count <= 100 * 1024 * 1024 else {
            throw ReportError.message("The template must be between 1 byte and 100 MiB.")
        }
        return try withWork(parent: FileManager.default.temporaryDirectory) { work in
            let archive = work.appendingPathComponent("template.docx")
            try data.write(to: archive)
            let entriesData = try run("/usr/bin/unzip", ["-Z", "-1", archive.path], limit: 8 * 1024 * 1024)
            guard let entriesText = String(data: entriesData, encoding: .utf8) else {
                throw ReportError.message("The template has invalid package entry names.")
            }
            let entries = entriesText.split(separator: "\n").map(String.init)
            guard Set(entries).count == entries.count else {
                throw ReportError.message("The template contains duplicate package entries.")
            }
            let parts = ["word/document.xml"] + entries.filter {
                $0.range(of: #"^word/(header|footer)[0-9]+\.xml$"#, options: .regularExpression) != nil
            }.sorted()
            var pictures: [DocxPicture] = []
            var imageCache: [String: Data] = [:]
            var totalImages = 0
            for part in parts {
                let xml = try readXML(archive, part)
                let nodes = try imageNodes(xml)
                if nodes.isEmpty { continue }
                let relations = try readXML(archive, relationshipPath(part))
                for (index, node) in nodes.enumerated() {
                    let id = try relationshipID(node)
                    guard let relation = try findRelationship(relations, id: id),
                          relation.attribute(forName: "TargetMode")?.stringValue != "External",
                          relation.attribute(forName: "Type")?.stringValue == officeRel + "/image",
                          let target = relation.attribute(forName: "Target")?.stringValue else {
                        throw ReportError.message("The template contains an unsupported image reference in \(part).")
                    }
                    let path = try resolveTarget(part: part, target: target)
                    let image: Data
                    if let cached = imageCache[path] {
                        image = cached
                    } else {
                        image = try readEntry(archive, path, limit: 32 * 1024 * 1024)
                        totalImages += image.count
                        guard totalImages <= 100 * 1024 * 1024 else {
                            throw ReportError.message("The template contains too much embedded image data.")
                        }
                        imageCache[path] = image
                    }
                    guard pictures.count < 600 else { throw ReportError.message("The template contains more than 600 pictures.") }
                    pictures.append(DocxPicture(id: pictures.count, part: part, partIndex: index, data: image))
                }
            }
            guard !pictures.isEmpty else { throw ReportError.message("No embedded pictures were found in the template.") }
            return DocxPictureSwap(template: data, pictures: pictures)
        }
    }

    func save(to destination: URL, replacements: [Int: Data]) throws {
        guard !replacements.isEmpty else { throw ReportError.message("Choose at least one image to replace.") }
        let signature = Data([137, 80, 78, 71, 13, 10, 26, 10])
        guard replacements.allSatisfy({ $0.key >= 0 && $0.key < pictures.count &&
            $0.value.count <= 32 * 1024 * 1024 && $0.value.starts(with: signature) }) else {
            throw ReportError.message("An image selection is invalid or is not a PNG image.")
        }
        try Self.withWork(parent: destination.deletingLastPathComponent()) { work in
            let archive = work.appendingPathComponent("template.docx")
            try template.write(to: archive)
            let types = try Self.readXML(archive, "[Content_Types].xml")
            try Self.ensurePNGType(types)
            var updated = ["[Content_Types].xml"]
            let groups = Dictionary(grouping: pictures.filter { replacements[$0.id] != nil }, by: \.part)
            for (part, selected) in groups {
                let xml = try Self.readXML(archive, part)
                let relPath = Self.relationshipPath(part)
                let rels = try Self.readXML(archive, relPath)
                let nodes = try Self.imageNodes(xml)
                guard let root = rels.rootElement() else { throw ReportError.message("Invalid image relationships.") }
                for picture in selected {
                    guard picture.partIndex < nodes.count, let bytes = replacements[picture.id] else {
                        throw ReportError.message("The template picture selection is invalid.")
                    }
                    let id = "rId" + UUID().uuidString.replacingOccurrences(of: "-", with: "")
                    let imageName = "sundiality-" + UUID().uuidString + ".png"
                    let relation = XMLElement(name: "Relationship", uri: Self.packageRel)
                    relation.addAttribute(XMLNode.attribute(withName: "Id", stringValue: id) as! XMLNode)
                    relation.addAttribute(XMLNode.attribute(withName: "Type", stringValue: Self.officeRel + "/image") as! XMLNode)
                    relation.addAttribute(XMLNode.attribute(withName: "Target", stringValue: "media/" + imageName) as! XMLNode)
                    root.addChild(relation)
                    let node = nodes[picture.partIndex]
                    let attribute = node.localName == "blip" ? "embed" : "id"
                    guard let current = node.attributes?.first(where: { $0.localName == attribute && $0.uri == Self.officeRel }) else {
                        throw ReportError.message("The template image reference is invalid.")
                    }
                    current.stringValue = id
                    let imagePath = "word/media/" + imageName
                    try Self.write(bytes, path: imagePath, in: work)
                    updated.append(imagePath)
                }
                try Self.write(xml.xmlData, path: part, in: work)
                try Self.write(rels.xmlData, path: relPath, in: work)
                updated.append(part)
                updated.append(relPath)
            }
            try Self.write(types.xmlData, path: "[Content_Types].xml", in: work)
            let existing = updated.filter { !$0.hasPrefix("word/media/") }.map {
                $0 == "[Content_Types].xml" ? "\\[Content_Types\\].xml" : $0
            }
            _ = try Self.run("/usr/bin/zip", ["-q", "-d", archive.path] + existing, limit: 1024 * 1024, directory: work)
            _ = try Self.run("/usr/bin/zip", ["-q", "-X", archive.path] + updated, limit: 1024 * 1024, directory: work)
            guard rename(archive.path, destination.path) == 0 else {
                throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
            }
        }
    }

    private static func withWork<T>(parent: URL, _ body: (URL) throws -> T) throws -> T {
        let work = parent.appendingPathComponent(".sundiality-" + UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: work, withIntermediateDirectories: false,
                                                attributes: [.posixPermissions: 0o700])
        var result: Result<T, Error>
        do { result = .success(try body(work)) } catch { result = .failure(error) }
        do { try FileManager.default.removeItem(at: work) }
        catch {
            let cleanup = "Could not remove temporary files at \(work.path): \(error.localizedDescription)"
            if case .failure(let original) = result {
                throw ReportError.message("\(original.localizedDescription) \(cleanup)")
            }
            throw ReportError.message(cleanup)
        }
        return try result.get()
    }

    private static func run(_ executable: String, _ arguments: [String], limit: Int, directory: URL? = nil) throws -> Data {
        let process = Process()
        let pipe = Pipe()
        process.executableURL = URL(fileURLWithPath: executable)
        process.arguments = arguments
        process.currentDirectoryURL = directory
        process.standardOutput = pipe
        process.standardError = FileHandle.nullDevice
        try process.run()
        var output = Data()
        while let chunk = try pipe.fileHandleForReading.read(upToCount: 8192), !chunk.isEmpty {
            if output.count + chunk.count > limit {
                process.terminate()
                process.waitUntilExit()
                throw ReportError.message("A document part exceeds the size limit.")
            }
            output.append(chunk)
        }
        process.waitUntilExit()
        guard process.terminationStatus == 0 else { throw ReportError.message("Could not read or update the Word document.") }
        return output
    }

    private static func readEntry(_ archive: URL, _ path: String, limit: Int) throws -> Data {
        let escaped = path.replacingOccurrences(of: "\\", with: "\\\\")
            .replacingOccurrences(of: "[", with: "\\[").replacingOccurrences(of: "]", with: "\\]")
            .replacingOccurrences(of: "*", with: "\\*").replacingOccurrences(of: "?", with: "\\?")
        return try run("/usr/bin/unzip", ["-p", archive.path, escaped], limit: limit)
    }

    private static func readXML(_ archive: URL, _ path: String) throws -> XMLDocument {
        let data = try readEntry(archive, path, limit: 8 * 1024 * 1024)
        let source: String?
        if data.starts(with: [0xff, 0xfe]) { source = String(data: data, encoding: .utf16LittleEndian) }
        else if data.starts(with: [0xfe, 0xff]) { source = String(data: data, encoding: .utf16BigEndian) }
        else { source = String(data: data, encoding: .utf8) }
        guard let source = source else { throw ReportError.message("Unsupported XML encoding in \(path).") }
        if source.range(of: "<!DOCTYPE", options: .caseInsensitive) != nil {
            throw ReportError.message("The template contains an unsupported XML document type.")
        }
        return try XMLDocument(data: data, options: [.nodeLoadExternalEntitiesNever, .nodePreserveWhitespace])
    }

    private static func imageNodes(_ xml: XMLDocument) throws -> [XMLElement] {
        let nodes = try xml.nodes(forXPath: "//*[local-name()='blip' or local-name()='imagedata']")
        if nodes.compactMap({ $0 as? XMLElement }).contains(where: { node in
            node.localName == "blip" && node.uri == drawing &&
                (node.attributes?.contains { $0.localName == "link" && $0.uri == officeRel } ?? false)
        }) {
            throw ReportError.message("The template contains an unsupported linked image.")
        }
        let images = nodes.compactMap { $0 as? XMLElement }.filter { node in
            let name = node.localName == "blip" ? "embed" : "id"
            let validNamespace = node.localName == "blip" ? node.uri == drawing : node.uri == "urn:schemas-microsoft-com:vml"
            return validNamespace && (node.attributes?.contains { $0.localName == name && $0.uri == officeRel } ?? false)
        }
        for image in images {
            var ancestor = image.parent
            while let node = ancestor {
                if node.localName == "AlternateContent" && node.uri == "http://schemas.openxmlformats.org/markup-compatibility/2006" {
                    throw ReportError.message("The template contains an unsupported alternate image representation.")
                }
                ancestor = node.parent
            }
        }
        return images
    }

    private static func relationshipID(_ node: XMLElement) throws -> String {
        let name = node.localName == "blip" ? "embed" : "id"
        guard let value = node.attributes?.first(where: { $0.localName == name && $0.uri == officeRel })?.stringValue else {
            throw ReportError.message("The template image reference is invalid.")
        }
        return value
    }

    private static func findRelationship(_ xml: XMLDocument, id: String) throws -> XMLElement? {
        guard let root = xml.rootElement(), root.localName == "Relationships", root.uri == packageRel else {
            throw ReportError.message("Invalid image relationships.")
        }
        return root.children?.compactMap { $0 as? XMLElement }.first {
            $0.localName == "Relationship" && $0.uri == packageRel && $0.attribute(forName: "Id")?.stringValue == id
        }
    }

    private static func relationshipPath(_ part: String) -> String {
        "word/_rels/" + String(part.dropFirst("word/".count)) + ".rels"
    }

    private static func resolveTarget(part: String, target: String) throws -> String {
        guard let base = URL(string: "https://docx.invalid/" + part),
              let resolved = URL(string: target, relativeTo: base)?.absoluteURL,
              resolved.scheme == "https", resolved.host == "docx.invalid",
              resolved.query == nil, resolved.fragment == nil,
              let path = resolved.path.removingPercentEncoding, !path.isEmpty else {
            throw ReportError.message("The template contains an invalid image path.")
        }
        return String(path.drop(while: { $0 == "/" }))
    }

    private static func ensurePNGType(_ xml: XMLDocument) throws {
        guard let root = xml.rootElement(), root.localName == "Types", root.uri == typesNamespace else {
            throw ReportError.message("Invalid document content types.")
        }
        for element in root.children?.compactMap({ $0 as? XMLElement }) ?? [] {
            if element.localName == "Default", element.uri == typesNamespace,
               element.attribute(forName: "Extension")?.stringValue?.lowercased() == "png" {
                guard element.attribute(forName: "ContentType")?.stringValue == "image/png" else {
                    throw ReportError.message("The template has an incompatible PNG content type.")
                }
                return
            }
        }
        let element = XMLElement(name: "Default", uri: typesNamespace)
        element.addAttribute(XMLNode.attribute(withName: "Extension", stringValue: "png") as! XMLNode)
        element.addAttribute(XMLNode.attribute(withName: "ContentType", stringValue: "image/png") as! XMLNode)
        root.addChild(element)
    }

    private static func write(_ data: Data, path: String, in directory: URL) throws {
        let url = directory.appendingPathComponent(path)
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try data.write(to: url)
    }
}
