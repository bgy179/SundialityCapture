import AppKit
import CoreGraphics
import SwiftUI
import UniformTypeIdentifiers

struct CaptureItem: Identifiable {
    let id = UUID()
    var url: URL
    let thumbnail: NSImage
}

enum CaptureError: LocalizedError {
    case message(String)
    var errorDescription: String? {
        switch self {
        case .message(let text): return text
        }
    }
}

enum ScreenCapture {
    static func fullScreen() throws -> Data {
        var count: UInt32 = 0
        guard CGGetActiveDisplayList(0, nil, &count) == .success, count > 0 else {
            throw CaptureError.message("Could not find any active displays.")
        }
        var displays = [CGDirectDisplayID](repeating: 0, count: Int(count))
        guard CGGetActiveDisplayList(count, &displays, &count) == .success else {
            throw CaptureError.message("Could not enumerate displays.")
        }
        displays = Array(displays.prefix(Int(count)))
        var frames: [(CGRect, CGImage)] = []
        for display in displays {
            guard let image = CGDisplayCreateImage(display) else {
                throw CaptureError.message("Could not capture a display. Check Screen Recording permission.")
            }
            frames.append((CGDisplayBounds(display), image))
        }
        return try compose(frames)
    }

    static func compose(_ frames: [(CGRect, CGImage)]) throws -> Data {
        guard !frames.isEmpty else { throw CaptureError.message("No displays to capture.") }
        let bounds = frames.map(\.0).reduce(CGRect.null) { $0.union($1) }
        guard bounds.width > 0, bounds.height > 0,
              frames.allSatisfy({ $0.0.width > 0 && $0.0.height > 0 }) else {
            throw CaptureError.message("Invalid display dimensions.")
        }
        let scale = frames.map { max(CGFloat($0.1.width) / $0.0.width, CGFloat($0.1.height) / $0.0.height) }.max()!
        let width = Int(ceil(bounds.width * scale))
        let height = Int(ceil(bounds.height * scale))
        guard width > 0, height > 0, width <= 32768, height <= 32768,
              Double(width) * Double(height) <= 100_000_000 else {
            throw CaptureError.message("The combined desktop is too large to capture.")
        }
        guard let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8,
                                      bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(),
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else {
            throw CaptureError.message("Could not allocate the screenshot.")
        }
        context.setFillColor(NSColor.black.cgColor)
        context.fill(CGRect(x: 0, y: 0, width: width, height: height))
        for (frame, image) in frames {
            let rect = CGRect(x: (frame.minX - bounds.minX) * scale,
                              y: (bounds.maxY - frame.maxY) * scale,
                              width: frame.width * scale, height: frame.height * scale)
            context.draw(image, in: rect)
        }
        guard let image = context.makeImage(),
              let data = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:]) else {
            throw CaptureError.message("Could not encode the screenshot.")
        }
        return data
    }
}

@MainActor
final class CaptureModel: ObservableObject {
    @Published var items: [CaptureItem] = []
    @Published var selection: Set<UUID> = []
    @Published var status = "Ready."
    @Published var busy = false
    private var anchor: UUID?
    let directory: URL

    init() {
        directory = FileManager.default.urls(for: .picturesDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("SundialityCapture", isDirectory: true)
    }

    var selectedURLs: [URL] { items.filter { selection.contains($0.id) }.map(\.url) }

    func select(_ id: UUID, modifiers: NSEvent.ModifierFlags) {
        guard let index = items.firstIndex(where: { $0.id == id }) else { return }
        if modifiers.contains(.shift), let anchor = anchor,
           let start = items.firstIndex(where: { $0.id == anchor }) {
            let ids = Set(items[min(start, index)...max(start, index)].map(\.id))
            selection = modifiers.contains(.command) ? selection.union(ids) : ids
        } else if modifiers.contains(.command) {
            if selection.contains(id) { selection.remove(id) } else { selection.insert(id) }
            anchor = id
        } else {
            selection = [id]
            anchor = id
        }
    }

    func alert(_ title: String, _ detail: String) {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = detail
        alert.alertStyle = .warning
        alert.runModal()
    }

    private func prepareDirectory() throws {
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
    }

    func capture(region: Bool) {
        guard !busy else { return }
        guard CGPreflightScreenCaptureAccess() || CGRequestScreenCaptureAccess() else {
            alert("Screen Recording permission required",
                  "Allow Sundiality Capture in System Settings > Privacy & Security > Screen & System Audio Recording, then restart the app.")
            return
        }
        do {
            try prepareDirectory()
        } catch {
            alert("Could not prepare save folder", error.localizedDescription)
            return
        }
        let formatter = DateFormatter()
        formatter.dateFormat = "yyyyMMdd_HHmmss_SSS"
        let name = formatter.string(from: Date()) + "_" + UUID().uuidString.prefix(8) + ".png"
        let destination = directory.appendingPathComponent(name)
        busy = true
        status = region ? "Select an area, or press Escape to cancel." : "Capturing displays..."
        NSApp.hide(nil)
        DispatchQueue.global(qos: .userInitiated).asyncAfter(deadline: .now() + 0.4) {
            do {
                if region {
                    let process = Process()
                    process.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
                    process.arguments = ["-i", "-x", "-t", "png", destination.path]
                    try process.run()
                    process.waitUntilExit()
                    guard process.terminationStatus == 0 else {
                        throw CaptureError.message("The macOS screen capture tool failed (exit \(process.terminationStatus)).")
                    }
                    guard FileManager.default.fileExists(atPath: destination.path) else {
                        DispatchQueue.main.async { self.finishCapture(nil) }
                        return
                    }
                } else {
                    let png = try ScreenCapture.fullScreen()
                    try png.write(to: destination, options: .withoutOverwriting)
                }
                DispatchQueue.main.async { self.finishCapture(destination) }
            } catch {
                DispatchQueue.main.async {
                    self.finishCapture(nil)
                    self.alert("Capture failed", error.localizedDescription)
                }
            }
        }
    }

    private func finishCapture(_ url: URL?) {
        busy = false
        NSApp.unhide(nil)
        NSApp.activate(ignoringOtherApps: true)
        guard let url = url else {
            status = "Capture cancelled or failed."
            return
        }
        guard let image = NSImage(contentsOf: url) else {
            status = "Could not load capture."
            alert("Image saved but could not be displayed", url.path)
            return
        }
        items.insert(CaptureItem(url: url, thumbnail: image), at: 0)
        status = "Capture saved."
    }

    func openFolder() {
        do {
            try prepareDirectory()
            if !NSWorkspace.shared.open(directory) {
                alert("Could not open save folder", directory.path)
            }
        } catch {
            alert("Could not open save folder", error.localizedDescription)
        }
    }

    func open(_ item: CaptureItem) {
        if !NSWorkspace.shared.open(item.url) {
            alert("Could not open image", item.url.path)
        }
    }

    func rename() {
        guard let id = selection.first, selection.count == 1,
              let index = items.firstIndex(where: { $0.id == id }) else { return }
        let prompt = NSAlert()
        prompt.messageText = "Rename image"
        prompt.informativeText = "Keep the .png extension."
        prompt.addButton(withTitle: "Rename")
        prompt.addButton(withTitle: "Cancel")
        let field = NSTextField(string: items[index].url.lastPathComponent)
        field.frame.size = NSSize(width: 350, height: 24)
        prompt.accessoryView = field
        guard prompt.runModal() == .alertFirstButtonReturn else { return }
        let name = field.stringValue
        guard !name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              !name.contains("/"), !name.contains(":"), !name.hasSuffix(" "), !name.hasSuffix("."),
              URL(fileURLWithPath: name).pathExtension.lowercased() == "png",
              !URL(fileURLWithPath: name).deletingPathExtension().lastPathComponent.isEmpty else {
            alert("Invalid file name", "Enter a valid file name and keep the .png extension.")
            return
        }
        let source = items[index].url
        let destination = directory.appendingPathComponent(name)
        guard source != destination else { return }
        do {
            try FileManager.default.moveItem(at: source, to: destination)
            items[index].url = destination
        } catch {
            alert("Could not rename image", error.localizedDescription)
        }
    }

    func delete() {
        guard let id = selection.first, selection.count == 1,
              let index = items.firstIndex(where: { $0.id == id }) else { return }
        let prompt = NSAlert()
        prompt.messageText = "Permanently delete this image?"
        prompt.informativeText = items[index].url.lastPathComponent
        prompt.alertStyle = .warning
        prompt.addButton(withTitle: "Cancel")
        prompt.addButton(withTitle: "Delete")
        guard prompt.runModal() == .alertSecondButtonReturn else { return }
        do {
            try FileManager.default.removeItem(at: items[index].url)
            items.remove(at: index)
            selection.remove(id)
            status = "Image deleted."
        } catch {
            alert("Could not delete image", error.localizedDescription)
        }
    }
}

struct MainView: View {
    @StateObject private var model = CaptureModel()
    @State private var showReport = false
    @State private var showSettings = false
    @State private var showTemplateSwap = false
    private let columns = [GridItem(.adaptive(minimum: 180), spacing: 12)]

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Button("Region Capture") { model.capture(region: true) }
                Button("Full Screen") { model.capture(region: false) }
                Button("Open Save Folder") { model.openFolder() }
                Button("Rename") { model.rename() }.disabled(model.selection.count != 1)
                Button("Delete") { model.delete() }.disabled(model.selection.count != 1)
                Button("DeepSeek Report") { showReport = true }.disabled(model.selection.isEmpty)
            }
            .disabled(model.busy)
            HStack {
                Text("Command/Shift-click to select images; double-click an image to open it.")
                    .font(.caption).foregroundColor(.secondary)
                Spacer()
                Button("Replace Template Pictures") { showTemplateSwap = true }.disabled(model.selection.isEmpty)
                Button("DeepSeek Settings") { showSettings = true }
            }
            .disabled(model.busy)
            ScrollView {
                LazyVGrid(columns: columns, spacing: 12) {
                    ForEach(model.items) { item in
                        VStack {
                            Image(nsImage: item.thumbnail).resizable().scaledToFit()
                                .frame(width: 170, height: 110)
                            Text(item.url.lastPathComponent).lineLimit(2).frame(maxWidth: .infinity)
                        }
                        .padding(5)
                        .background(model.selection.contains(item.id) ? Color.accentColor.opacity(0.25) : Color.gray.opacity(0.08))
                        .cornerRadius(6)
                        .contentShape(Rectangle())
                        .onTapGesture(count: 2) { model.open(item) }
                        .onTapGesture { model.select(item.id, modifiers: NSEvent.modifierFlags) }
                    }
                }.padding(4)
            }
            Divider()
            Text("\(model.status) Captures this session: \(model.items.count)").font(.caption)
            Text("Save location: \(model.directory.path)").font(.caption).textSelection(.enabled)
        }
        .padding()
        .frame(minWidth: 850, minHeight: 450)
        .sheet(isPresented: $showReport) { ReportView(images: model.selectedURLs) }
        .sheet(isPresented: $showSettings) { DeepSeekSettingsView() }
        .sheet(isPresented: $showTemplateSwap) { TemplateSwapView(images: model.selectedURLs) }
    }
}

struct DeepSeekSettingsView: View {
    @Environment(\.dismiss) private var dismiss
    @State private var key = ""
    @State private var state = "Checking Keychain..."
    private let store = KeychainAPIKeyStore()

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("DeepSeek API Key").font(.headline)
            Text("The key is stored in your macOS Keychain. Enter a new key to add or replace it.")
            SecureField("API key", text: $key)
                .textFieldStyle(.roundedBorder)
            Text(state).font(.caption).foregroundColor(.secondary)
            HStack {
                Button("Save") { save() }.disabled(key.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                Button("Delete saved key") { delete() }
                Spacer()
                Button("Close") { dismiss() }
            }
        }
        .padding()
        .frame(width: 480)
        .onAppear { refresh() }
    }

    private func refresh() {
        do {
            state = try store.load() == nil ? "No key saved." : "A key is saved."
        } catch {
            state = "Could not read the saved key."
            showError(error)
        }
    }

    private func save() {
        do {
            try store.save(key)
            key = ""
            state = "Key saved."
        } catch {
            state = "Could not save the key."
            showError(error)
        }
    }

    private func delete() {
        let alert = NSAlert()
        alert.messageText = "Delete the saved API key?"
        alert.informativeText = "An environment variable, if set, can still be used."
        alert.alertStyle = .warning
        alert.addButton(withTitle: "Cancel")
        alert.addButton(withTitle: "Delete")
        guard alert.runModal() == .alertSecondButtonReturn else { return }
        do {
            try store.delete()
            key = ""
            state = "Saved key deleted."
        } catch {
            state = "Could not delete the saved key."
            showError(error)
        }
    }

    private func showError(_ error: Error) {
        let alert = NSAlert()
        alert.messageText = "DeepSeek Settings"
        alert.informativeText = error.localizedDescription
        alert.alertStyle = .warning
        alert.runModal()
    }
}

struct ReportView: View {
    let images: [URL]
    @Environment(\.dismiss) private var dismiss
    @State private var template: URL?
    @State private var instructions = DeepSeekClient.defaultPrompt
    @State private var report = ""
    @State private var state = "Ready."
    @State private var generating = false

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("\(images.count) images selected (in thumbnail list order).")
            HStack {
                Text(template?.path ?? "No Word template selected").lineLimit(1)
                Spacer()
                Button("Choose Word template") { chooseTemplate() }.disabled(generating)
            }
            Text("DeepSeek message (editable):")
            TextEditor(text: $instructions).frame(height: 75).border(Color.gray.opacity(0.4))
            Text("Report text (Word export appends the selected images):")
            TextEditor(text: $report).border(Color.gray.opacity(0.4))
            Text(state).font(.caption)
            HStack {
                Button("Generate") { generate() }.disabled(generating)
                Button("Save text...") { save() }.disabled(generating || report.isEmpty)
                Button("Save Word...") { saveWord() }.disabled(generating || report.isEmpty)
                Spacer()
                Button("Close") { dismiss() }.disabled(generating)
            }
        }
        .padding()
        .frame(minWidth: 650, minHeight: 540)
        .interactiveDismissDisabled(generating)
    }

    private func chooseTemplate() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [UTType(filenameExtension: "doc")!, UTType(filenameExtension: "docx")!]
        panel.allowsMultipleSelection = false
        if panel.runModal() == .OK { template = panel.url }
    }

    private func generate() {
        let key: String
        do {
            key = try DeepSeekCredentials.resolve(
                store: KeychainAPIKeyStore(),
                environmentKey: ProcessInfo.processInfo.environment["DEEPSEEK_API_KEY"])
        } catch {
            showError(error.localizedDescription)
            return
        }
        guard let template = template else {
            showError("Choose a Word template first.")
            return
        }
        guard !instructions.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            showError("Enter a DeepSeek message first.")
            return
        }
        let alert = NSAlert()
        alert.messageText = "Send content to DeepSeek?"
        alert.informativeText = "The Word template, \(images.count) selected images and your message will be uploaded. The template expires after one hour. Usage may incur charges. DeepSeek returns text; Word export creates a new document locally without the template formatting."
        alert.alertStyle = .warning
        alert.addButton(withTitle: "Cancel")
        alert.addButton(withTitle: "Send")
        guard alert.runModal() == .alertSecondButtonReturn else { return }
        generating = true
        state = "Uploading and generating; this may take several minutes..."
        let prompt = instructions
        Task {
            do {
                let result = try await DeepSeekClient().generate(key: key, template: template, images: images, instructions: prompt)
                report = result.text
                state = result.finishReason == "stop" ? "Report generated." : "Response may be incomplete: \(result.finishReason)"
            } catch {
                state = "Report generation failed."
                showError(error.localizedDescription)
            }
            generating = false
        }
    }

    private func save() {
        let panel = NSSavePanel()
        panel.nameFieldStringValue = "DeepSeek-report.txt"
        panel.allowedContentTypes = [.plainText, UTType(filenameExtension: "md")!]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            try report.write(to: url, atomically: true, encoding: .utf8)
        } catch {
            showError("Could not save report: " + error.localizedDescription)
        }
    }

    private func saveWord() {
        let panel = NSSavePanel()
        panel.nameFieldStringValue = "DeepSeek-report.docx"
        panel.allowedContentTypes = [UTType(filenameExtension: "docx")!]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        let text = report
        let selectedImages = images
        generating = true
        state = "Saving Word document..."
        Task {
            do {
                try await Task.detached {
                    try WordReport.save(text: text, images: selectedImages, to: url)
                }.value
                state = "Word document saved."
            } catch {
                state = "Could not save Word document."
                showError(error.localizedDescription)
            }
            generating = false
        }
    }

    private func showError(_ message: String) {
        let alert = NSAlert()
        alert.messageText = "DeepSeek Report"
        alert.informativeText = message
        alert.alertStyle = .warning
        alert.runModal()
    }
}

#if !TESTING
@main
struct SundialityCaptureApp: App {
    var body: some Scene {
        WindowGroup("Sundiality Capture") {
            MainView()
        }
        .defaultSize(width: 900, height: 600)
    }
}
#endif
