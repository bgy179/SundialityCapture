import AppKit
import Foundation
import ImageIO
import Security

enum TestFailure: Error {
    case failed(String)
}

func expect(_ condition: @autoclosure () -> Bool, _ message: String) throws {
    if !condition() { throw TestFailure.failed(message) }
}

func image(width: Int, height: Int, color: NSColor) throws -> CGImage {
    guard let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8,
                                  bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(),
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else {
        throw TestFailure.failed("Could not create image context")
    }
    context.setFillColor(color.cgColor)
    context.fill(CGRect(x: 0, y: 0, width: width, height: height))
    guard let image = context.makeImage() else { throw TestFailure.failed("Could not create image") }
    return image
}

func png(_ image: CGImage) throws -> Data {
    guard let data = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:]) else {
        throw TestFailure.failed("Could not encode image")
    }
    return data
}

func gradient(reverse: Bool) throws -> Data {
    guard let context = CGContext(data: nil, width: 180, height: 160, bitsPerComponent: 8,
                                  bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(),
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else {
        throw TestFailure.failed("Could not create gradient context")
    }
    for x in 0..<9 {
        let value = CGFloat((reverse ? 8 - x : x) * 31) / 255
        context.setFillColor(CGColor(red: value, green: value, blue: value, alpha: 1))
        context.fill(CGRect(x: x * 20, y: 0, width: 20, height: 160))
    }
    guard let image = context.makeImage() else { throw TestFailure.failed("Could not create gradient") }
    return try png(image)
}

func unzip(_ path: URL, entry: String) throws -> Data {
    let process = Process()
    let output = Pipe()
    process.executableURL = URL(fileURLWithPath: "/usr/bin/unzip")
    process.arguments = ["-p", path.path, entry]
    process.standardOutput = output
    try process.run()
    let data = output.fileHandleForReading.readDataToEndOfFile()
    process.waitUntilExit()
    guard process.terminationStatus == 0 else { throw TestFailure.failed("Could not read \(entry)") }
    return data
}

final class MockProtocol: URLProtocol {
    static var requests: [URLRequest] = []
    static var bodies: [Data] = []
    static var status = 200
    static var matchingResponse: String?
    static var finishReason = "stop"

    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func startLoading() {
        Self.requests.append(request)
        if let body = request.httpBody {
            Self.bodies.append(body)
        } else if let stream = request.httpBodyStream {
            stream.open()
            var body = Data()
            var buffer = [UInt8](repeating: 0, count: 4096)
            while stream.hasBytesAvailable {
                let count = stream.read(&buffer, maxLength: buffer.count)
                if count <= 0 { break }
                body.append(contentsOf: buffer.prefix(count))
            }
            stream.close()
            Self.bodies.append(body)
        } else {
            Self.bodies.append(Data())
        }
        let response = HTTPURLResponse(url: request.url!, statusCode: Self.status, httpVersion: nil, headerFields: nil)!
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        let json: [String: Any] = request.url!.path == "/files"
            ? ["id": "file-123"]
            : ["choices": [["message": ["content": Self.matchingResponse ?? "Report"], "finish_reason": Self.finishReason]]]
        client?.urlProtocol(self, didLoad: try! JSONSerialization.data(withJSONObject: json))
        client?.urlProtocolDidFinishLoading(self)
    }
    override func stopLoading() {}
}

final class MockKeychain {
    var value: Data?
    var failure: OSStatus?
    var operations: KeychainOperations {
        KeychainOperations(
            copy: { _ in
                if let failure = self.failure { return (failure, nil) }
                guard let value = self.value else { return (errSecItemNotFound, nil) }
                return (errSecSuccess, value as CFData)
            },
            update: { _, attributes in
                if let failure = self.failure { return failure }
                guard self.value != nil else { return errSecItemNotFound }
                self.value = (attributes as NSDictionary)[kSecValueData] as? Data
                return errSecSuccess
            },
            add: { attributes in
                if let failure = self.failure { return failure }
                self.value = (attributes as NSDictionary)[kSecValueData] as? Data
                return errSecSuccess
            },
            delete: { _ in
                if let failure = self.failure { return failure }
                guard self.value != nil else { return errSecItemNotFound }
                self.value = nil
                return errSecSuccess
            }
        )
    }
}

@main
struct Tests {
    static func main() async throws {
        let ascending = try gradient(reverse: false)
        let descending = try gradient(reverse: true)
        let nearest = try ImageHash.match(originals: [ascending], candidates: [descending, ascending])[0]
        try expect(nearest.candidate == 1 && nearest.distance == 0 && !nearest.tied,
                   "Local matching did not select the identical image")
        let tied = try ImageHash.match(originals: [ascending], candidates: [ascending, ascending])[0]
        try expect(tied.tied && tied.candidate == 0, "Ties must select the first candidate")
        let distant = try ImageHash.match(originals: [ascending], candidates: [descending])[0]
        try expect(distant.distance > 10 && distant.candidate == 0,
                   "The closest candidate must be returned even for dissimilar images")
        let replacements = selectedTemplateReplacements(
            matches: [0: 0, 1: 1], selected: [1], candidates: [ascending, descending])
        try expect(replacements == [1: descending],
                   "An unchecked picture with an existing match must not be replaced")
        do {
            _ = try ImageHash.match(originals: [Data([1, 2])], candidates: [ascending])
            throw TestFailure.failed("Invalid images must fail local matching")
        } catch is ReportError {}

        let keychain = MockKeychain()
        let store = KeychainAPIKeyStore(operations: keychain.operations)
        let empty = try store.load()
        try expect(empty == nil, "Empty Keychain should not have a key")
        try store.save(" first-key \n")
        let firstKey = try store.load()
        try expect(firstKey == "first-key", "Key was not saved and trimmed")
        try store.save("second-key")
        let secondKey = try store.load()
        try expect(secondKey == "second-key", "Existing key was not replaced")
        let saved = try DeepSeekCredentials.resolve(store: store, environmentKey: "environment-key")
        try expect(saved == "second-key", "Saved key must take precedence")
        try store.delete()
        try store.delete()
        let fallback = try DeepSeekCredentials.resolve(store: store, environmentKey: " environment-key ")
        try expect(fallback == "environment-key", "Environment fallback did not work")
        do {
            _ = try DeepSeekCredentials.resolve(store: store, environmentKey: nil)
            throw TestFailure.failed("Missing API key was accepted")
        } catch is ReportError {}
        do {
            try store.save(" \n ")
            throw TestFailure.failed("Empty API key was accepted")
        } catch is ReportError {}
        keychain.failure = errSecInteractionNotAllowed
        do {
            _ = try DeepSeekCredentials.resolve(store: store, environmentKey: "environment-key")
            throw TestFailure.failed("Keychain error was silently ignored")
        } catch is ReportError {}

        let red = try image(width: 4, height: 4, color: .red)
        let blue = try image(width: 4, height: 4, color: .blue)
        let combined = try ScreenCapture.compose([
            (CGRect(x: -2, y: 0, width: 2, height: 2), red),
            (CGRect(x: 0, y: 1, width: 2, height: 2), blue)
        ])
        guard let source = CGImageSourceCreateWithData(combined as CFData, nil),
              let result = CGImageSourceCreateImageAtIndex(source, 0, nil) else {
            throw TestFailure.failed("Could not read combined PNG")
        }
        try expect(result.width == 8 && result.height == 6, "Mixed-position desktop bounds are incorrect")
        let rep = NSBitmapImageRep(cgImage: result)
        guard let redPixel = rep.colorAt(x: 1, y: 1)?.usingColorSpace(.deviceRGB),
              let bluePixel = rep.colorAt(x: 6, y: 4)?.usingColorSpace(.deviceRGB) else {
            throw TestFailure.failed("Could not inspect composed pixels")
        }
        try expect(redPixel.redComponent > 0.9 && bluePixel.blueComponent > 0.9, "Display placement or orientation is incorrect")
        do {
            _ = try ScreenCapture.compose([])
            throw TestFailure.failed("Empty display list was accepted")
        } catch is CaptureError {}

        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: directory) }
        let template = directory.appendingPathComponent("template.docx")
        let first = directory.appendingPathComponent("first.png")
        let second = directory.appendingPathComponent("second.png")
        try Data("template".utf8).write(to: template)
        try png(red).write(to: first)
        try png(blue).write(to: second)
        let document = directory.appendingPathComponent("report.docx")
        try WordReport.save(text: "测试 & <report>\nSecond line", images: [first, second], to: document)
        let documentXML = try unzip(document, entry: "word/document.xml")
        _ = try XMLDocument(data: documentXML, options: [])
        let body = String(data: documentXML, encoding: .utf8)!
        try expect(body.contains("测试 &amp; &lt;report&gt;") && body.contains("Second line"), "Report text was not exported")
        try expect(body.contains("rId1") && body.contains("rId2"), "Image references were not exported")
        let relationships = try unzip(document, entry: "word/_rels/document.xml.rels")
        _ = try XMLDocument(data: relationships, options: [])
        let firstImage = try unzip(document, entry: "word/media/image1.png")
        let secondImage = try unzip(document, entry: "word/media/image2.png")
        let originalFirst = try Data(contentsOf: first)
        let originalSecond = try Data(contentsOf: second)
        try expect(firstImage == originalFirst && secondImage == originalSecond, "Images were not embedded in order")
        let snapshot = try Data(contentsOf: document)
        let swap = try DocxPictureSwap.load(document)
        try expect(swap.pictures.count == 2, "Template pictures were not found")
        let swapped = directory.appendingPathComponent("swapped.docx")
        try swap.save(to: swapped, replacements: [0: originalSecond])
        let unchangedSource = try Data(contentsOf: document)
        try expect(unchangedSource == snapshot, "The original template was modified")
        let swappedXML = try XMLDocument(data: unzip(swapped, entry: "word/document.xml"), options: [])
        let originalXML = try XMLDocument(data: unzip(document, entry: "word/document.xml"), options: [])
        try expect(swappedXML.rootElement()?.stringValue?.contains("测试 & <report>") == true, "Template text changed")
        let originalExtents = try originalXML.nodes(forXPath: "//*[local-name()='extent']").compactMap { $0 as? XMLElement }
        let swappedExtents = try swappedXML.nodes(forXPath: "//*[local-name()='extent']").compactMap { $0 as? XMLElement }
        try expect(originalExtents.map { $0.attribute(forName: "cx")?.stringValue } ==
                   swappedExtents.map { $0.attribute(forName: "cx")?.stringValue } &&
                   originalExtents.map { $0.attribute(forName: "cy")?.stringValue } ==
                   swappedExtents.map { $0.attribute(forName: "cy")?.stringValue }, "Picture dimensions changed")
        let blips = try swappedXML.nodes(forXPath: "//*[local-name()='blip']")
        try expect(blips.count == 2, "Picture occurrences changed")
        let firstId = (blips[0] as! XMLElement).attribute(forName: "r:embed")!.stringValue!
        let secondId = (blips[1] as! XMLElement).attribute(forName: "r:embed")!.stringValue!
        let swappedRels = try XMLDocument(data: unzip(swapped, entry: "word/_rels/document.xml.rels"), options: [])
        let relElements = swappedRels.rootElement()!.children!.compactMap { $0 as? XMLElement }
        func target(_ id: String) throws -> String {
            guard let path = relElements.first(where: { $0.attribute(forName: "Id")?.stringValue == id })?
                .attribute(forName: "Target")?.stringValue else { throw TestFailure.failed("Missing image relationship") }
            return "word/" + path
        }
        let replacedImage = try unzip(swapped, entry: target(firstId))
        let keptImage = try unzip(swapped, entry: target(secondId))
        try expect(replacedImage == originalSecond && keptImage == originalSecond, "Replacement or unselected picture is incorrect")
        let outputBeforeFailure = try Data(contentsOf: swapped)
        do {
            try swap.save(to: swapped, replacements: [0: Data("invalid".utf8)])
            throw TestFailure.failed("Invalid replacement was accepted")
        } catch is ReportError {}
        let outputAfterFailure = try Data(contentsOf: swapped)
        try expect(outputBeforeFailure == outputAfterFailure, "Invalid replacement overwrote output")
        let fixtureDirectory = directory.appendingPathComponent("shared-fixture")
        let fixtureWord = fixtureDirectory.appendingPathComponent("word")
        try FileManager.default.createDirectory(at: fixtureWord, withIntermediateDirectories: true)
        let sharedTemplate = directory.appendingPathComponent("shared.docx")
        try FileManager.default.copyItem(at: document, to: sharedTemplate)
        let sharedXML = try XMLDocument(data: unzip(document, entry: "word/document.xml"), options: [])
        let sharedBlips = try sharedXML.nodes(forXPath: "//*[local-name()='blip']")
        let sharedFirst = (sharedBlips[0] as! XMLElement).attribute(forName: "r:embed")!.stringValue!
        (sharedBlips[1] as! XMLElement).attribute(forName: "r:embed")!.stringValue = sharedFirst
        try sharedXML.xmlData.write(to: fixtureWord.appendingPathComponent("document.xml"))
        let update = Process()
        update.executableURL = URL(fileURLWithPath: "/usr/bin/zip")
        update.currentDirectoryURL = fixtureDirectory
        update.arguments = ["-q", sharedTemplate.path, "word/document.xml"]
        try update.run()
        update.waitUntilExit()
        try expect(update.terminationStatus == 0, "Could not create shared-image fixture")
        let shared = try DocxPictureSwap.load(sharedTemplate)
        let sharedOutput = directory.appendingPathComponent("shared-output.docx")
        try shared.save(to: sharedOutput, replacements: [0: originalSecond])
        let sharedResult = try DocxPictureSwap.load(sharedOutput)
        try expect(sharedResult.pictures[0].data == originalSecond && sharedResult.pictures[1].data == originalFirst,
                   "Replacing a shared picture changed another instance")
        let alternateTemplate = directory.appendingPathComponent("alternate.docx")
        try FileManager.default.copyItem(at: document, to: alternateTemplate)
        let alternateXML = try XMLDocument(data: unzip(document, entry: "word/document.xml"), options: [])
        let alternateImage = try alternateXML.nodes(forXPath: "//*[local-name()='blip']")[0]
        let alternateParent = alternateImage.parent as! XMLElement
        let imagePosition = alternateImage.index
        alternateImage.detach()
        let alternate = XMLElement(name: "mc:AlternateContent", uri: "http://schemas.openxmlformats.org/markup-compatibility/2006")
        alternate.addNamespace(XMLNode.namespace(withName: "mc", stringValue: "http://schemas.openxmlformats.org/markup-compatibility/2006") as! XMLNode)
        alternate.addChild(alternateImage)
        alternateParent.insertChild(alternate, at: imagePosition)
        try alternateXML.xmlData.write(to: fixtureWord.appendingPathComponent("document.xml"))
        let updateAlternate = Process()
        updateAlternate.executableURL = URL(fileURLWithPath: "/usr/bin/zip")
        updateAlternate.currentDirectoryURL = fixtureDirectory
        updateAlternate.arguments = ["-q", alternateTemplate.path, "word/document.xml"]
        try updateAlternate.run()
        updateAlternate.waitUntilExit()
        try expect(updateAlternate.terminationStatus == 0, "Could not create alternate-image fixture")
        do {
            _ = try DocxPictureSwap.load(alternateTemplate)
            throw TestFailure.failed("Alternate image representation was accepted")
        } catch is ReportError {}
        let textutil = Process()
        let textOutput = Pipe()
        textutil.executableURL = URL(fileURLWithPath: "/usr/bin/textutil")
        textutil.arguments = ["-convert", "txt", "-stdout", "-encoding", "UTF-8", document.path]
        textutil.standardOutput = textOutput
        try textutil.run()
        let converted = textOutput.fileHandleForReading.readDataToEndOfFile()
        textutil.waitUntilExit()
        let convertedText = String(data: converted, encoding: .utf8) ?? ""
        try expect(textutil.terminationStatus == 0 && convertedText.contains("测试 & <report>"), "Word document could not be opened")
        try WordReport.save(text: "Replaced", images: [], to: document)
        let previous = try Data(contentsOf: document)
        do {
            try WordReport.save(text: "Invalid\u{0}text", images: [first], to: document)
            throw TestFailure.failed("Invalid XML text was accepted")
        } catch is ReportError {}
        let afterFailure = try Data(contentsOf: document)
        try expect(previous == afterFailure, "A failed export overwrote the previous document")
        do {
            try WordReport.save(text: "Report", images: [directory.appendingPathComponent("missing.png")], to: document)
            throw TestFailure.failed("A missing image was accepted")
        } catch is CocoaError {}
        let afterMissingImage = try Data(contentsOf: document)
        try expect(previous == afterMissingImage, "A missing image overwrote the previous document")
        let remaining = try FileManager.default.contentsOfDirectory(atPath: directory.path)
        try expect(!remaining.contains(where: { $0.hasPrefix(".sundiality-") }), "Temporary report files remain")

        let config = URLSessionConfiguration.ephemeral
        config.protocolClasses = [MockProtocol.self]
        let client = DeepSeekClient(session: URLSession(configuration: config), baseURL: URL(string: "https://example.invalid")!)
        MockProtocol.requests = []
        MockProtocol.bodies = []
        let report = try await client.generate(key: "test-key", template: template, images: [first, second], instructions: "test")
        try expect(report.text == "Report" && report.finishReason == "stop", "Unexpected report result")
        try expect(MockProtocol.requests.count == 2, "Expected upload and completion requests")
        let upload = MockProtocol.requests[0]
        try expect(upload.value(forHTTPHeaderField: "Authorization") == "Bearer test-key", "Missing authorization")
        let uploadBody = String(data: MockProtocol.bodies[0], encoding: .utf8)!
        try expect(uploadBody.contains("rich_layout_recognition") && uploadBody.contains("3600"), "Missing upload parameters")
        let completion = MockProtocol.requests[1]
        try expect(completion.url?.path == "/chat/completions", "Unexpected completion URL")
        let json = try JSONSerialization.jsonObject(with: MockProtocol.bodies[1]) as! [String: Any]
        let messages = json["messages"] as! [[String: Any]]
        let blocks = messages[0]["content"] as! [[String: Any]]
        try expect(blocks[0]["file_id"] as? String == "file-123", "Uploaded file ID not used")
        try expect(blocks[1]["text"] as? String == "test", "Custom message was modified")
        let firstURL = (blocks[3]["image_url"] as! [String: String])["url"]!
        let secondURL = (blocks[5]["image_url"] as! [String: String])["url"]!
        let firstData = try Data(contentsOf: first).base64EncodedString()
        let secondData = try Data(contentsOf: second).base64EncodedString()
        try expect(firstURL.hasSuffix(firstData), "First image order is incorrect")
        try expect(secondURL.hasSuffix(secondData), "Second image order is incorrect")

        MockProtocol.requests = []
        MockProtocol.matchingResponse = "{\"matches\":[{\"template\":1,\"candidate\":2}]}"
        let suggestions = try await client.matchImages(key: "test-key", templateImages: [originalFirst], candidates: [originalFirst, originalSecond])
        try expect(suggestions == [0: 1], "Image matching did not preserve indices")
        let matchJSON = try JSONSerialization.jsonObject(with: MockProtocol.bodies.last!) as! [String: Any]
        let matchMessages = matchJSON["messages"] as! [[String: Any]]
        let matchBlocks = matchMessages[0]["content"] as! [[String: Any]]
        try expect(matchBlocks.count == 7, "Image matching request did not include all images")
        MockProtocol.matchingResponse = "{\"matches\":[{\"template\":1,\"candidate\":3}]}"
        do {
            _ = try await client.matchImages(key: "test-key", templateImages: [originalFirst], candidates: [originalFirst, originalSecond])
            throw TestFailure.failed("Invalid suggested index was accepted")
        } catch is ReportError {}
        MockProtocol.matchingResponse = "{\"matches\":[]}"
        let emptySuggestions = try await client.matchImages(key: "test-key", templateImages: [originalFirst], candidates: [originalSecond])
        try expect(emptySuggestions.isEmpty, "Empty suggestions should be accepted")
        for invalid in [
            "{\"matches\":[{\"template\":1,\"candidate\":1},{\"template\":1,\"candidate\":2}]}",
            "{\"matches\":[{\"template\":1,\"candidate\":1},{\"template\":2,\"candidate\":1}]}",
            "{\"matches\":[{\"template\":1.5,\"candidate\":1}]}"
        ] {
            MockProtocol.matchingResponse = invalid
            do {
                _ = try await client.matchImages(key: "test-key", templateImages: [originalFirst, originalSecond], candidates: [originalFirst, originalSecond])
                throw TestFailure.failed("Invalid suggestions were accepted")
            } catch is ReportError {
            } catch is DecodingError {}
        }
        MockProtocol.matchingResponse = "{\"matches\":[]}"
        MockProtocol.finishReason = "length"
        do {
            _ = try await client.matchImages(key: "test-key", templateImages: [originalFirst], candidates: [originalSecond])
            throw TestFailure.failed("Truncated suggestions were accepted")
        } catch is ReportError {}
        MockProtocol.finishReason = "stop"
        MockProtocol.matchingResponse = nil
        MockProtocol.requests = []
        do {
            _ = try await client.generate(key: "test", template: template, images: [first], instructions: " \n")
            throw TestFailure.failed("An empty message was accepted")
        } catch is ReportError {}
        try expect(MockProtocol.requests.isEmpty, "An empty message was uploaded")

        let large = directory.appendingPathComponent("large.png")
        try png(image(width: 8193, height: 1, color: .red)).write(to: large)
        do {
            _ = try await client.generate(key: "test", template: template, images: [large], instructions: "test")
            throw TestFailure.failed("Oversized image was accepted")
        } catch is ReportError {}
        try expect(MockProtocol.requests.isEmpty, "Invalid input was uploaded")

        let manyLarge = directory.appendingPathComponent("many-large.png")
        try png(image(width: 4097, height: 1, color: .blue)).write(to: manyLarge)
        do {
            _ = try await client.generate(key: "test", template: template, images: Array(repeating: manyLarge, count: 15), instructions: "test")
            throw TestFailure.failed("Image exceeding the 15-image limit was accepted")
        } catch is ReportError {}
        try expect(MockProtocol.requests.isEmpty, "Oversized selection was uploaded")

        MockProtocol.status = 401
        do {
            _ = try await client.generate(key: "test", template: template, images: [first], instructions: "test")
            throw TestFailure.failed("HTTP failure was accepted")
        } catch let error as ReportError {
            try expect(error.localizedDescription.contains("401"), "HTTP failure was not surfaced")
        }
        print("macOS tests passed")
    }
}
