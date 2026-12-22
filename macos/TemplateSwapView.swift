import AppKit
import ImageIO
import SwiftUI
import UniformTypeIdentifiers

func selectedTemplateReplacements(matches: [Int: Int], selected: Set<Int>, candidates: [Data]) -> [Int: Data] {
    Dictionary(uniqueKeysWithValues: matches.filter { selected.contains($0.key) }
        .map { ($0.key, candidates[$0.value]) })
}

struct TemplateSwapView: View {
    let images: [URL]
    @Environment(\.dismiss) private var dismiss
    @State private var templateURL: URL?
    @State private var template: DocxPictureSwap?
    @State private var candidates: [Data] = []
    @State private var selected: Set<Int> = []
    @State private var matches: [Int: Int] = [:]
    @State private var similarities: [Int: ImageHashMatch] = [:]
    @State private var busy = false
    @State private var state = "Choose a .docx template."

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Button("Choose Word template...") { chooseTemplate() }.disabled(busy)
                Text(templateURL?.lastPathComponent ?? "No template selected").lineLimit(1)
            }
            Text("Select template pictures to include in matching and replacement. Review or change every suggestion before saving.")
                .font(.caption)
            HStack {
                Button("Select all") {
                    if let template = template { selected = Set(template.pictures.map { $0.id }) }
                }
                .disabled(busy || selected.count == (template?.pictures.count ?? 0))
                Button("Deselect all") { selected.removeAll() }
                    .disabled(busy || selected.isEmpty)
            }
            ScrollView {
                VStack(alignment: .leading) {
                    if let template = template {
                        ForEach(template.pictures) { picture in
                            HStack {
                                Toggle("", isOn: Binding(
                                    get: { selected.contains(picture.id) },
                                    set: { if $0 { selected.insert(picture.id) } else { selected.remove(picture.id) } }
                                )).labelsHidden().disabled(busy)
                                pictureView(picture.data)
                                Text("Template \(picture.id + 1)\n\(picture.part)").font(.caption).frame(width: 135, alignment: .leading)
                                Picker("Replacement", selection: Binding(
                                    get: { matches[picture.id] ?? -1 },
                                    set: { if $0 < 0 { matches.removeValue(forKey: picture.id) } else { matches[picture.id] = $0 } }
                                )) {
                                    Text("Keep original").tag(-1)
                                    ForEach(Array(images.enumerated()), id: \.offset) { index, image in
                                        Text("\(index + 1): \(image.lastPathComponent)").tag(index)
                                    }
                                }.disabled(busy || candidates.count != images.count)
                                if let index = matches[picture.id], candidates.indices.contains(index) {
                                    pictureView(candidates[index])
                                }
                                if let score = similarities[picture.id] {
                                    Text("Closest #\(score.candidate + 1): \((64 - score.distance) * 100 / 64)%\n\(score.distance)/64\(score.tied ? " (tie)" : "")")
                                        .font(.caption)
                                }
                            }.padding(4)
                        }
                    }
                }
            }
            Text(state).font(.caption)
            HStack {
                Button("Suggest matches locally") { suggestLocal() }
                    .disabled(busy || selected.isEmpty || candidates.count != images.count)
                    .keyboardShortcut(.defaultAction)
                Button("Suggest matches with DeepSeek") { suggest() }
                    .disabled(busy || selected.isEmpty || candidates.count != images.count)
                Button("Save replaced Word...") { save() }
                    .disabled(busy || !matches.keys.contains(where: { selected.contains($0) }))
                Spacer()
                Button("Close") { dismiss() }.disabled(busy)
            }
        }
        .padding()
        .frame(minWidth: 850, minHeight: 500)
        .interactiveDismissDisabled(busy)
        .onAppear { loadCandidates() }
    }

    @ViewBuilder private func pictureView(_ data: Data) -> some View {
        if let image = NSImage(data: data) {
            Image(nsImage: image).resizable().scaledToFit().frame(width: 120, height: 80)
        } else {
            Text("Unsupported image").font(.caption).frame(width: 120, height: 80)
        }
    }

    private func loadCandidates() {
        busy = true
        let paths = images
        Task {
            do {
                candidates = try await Task.detached {
                    try paths.map { url in
                        let size = try url.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
                        guard size > 0, size <= DeepSeekClient.maxImage else {
                            throw ReportError.message("Could not read PNG screenshot: \(url.lastPathComponent)")
                        }
                        let data = try Data(contentsOf: url)
                        guard data.count <= DeepSeekClient.maxImage,
                              let source = CGImageSourceCreateWithData(data as CFData, nil),
                              CGImageSourceGetType(source) as String? == "public.png",
                              CGImageSourceCreateImageAtIndex(source, 0, nil) != nil else {
                            throw ReportError.message("Could not read PNG screenshot: \(url.lastPathComponent)")
                        }
                        return data
                    }
                }.value
                state = "Choose a .docx template."
            } catch {
                state = "Could not load screenshots."
                showError(error)
            }
            busy = false
        }
    }

    private func chooseTemplate() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [UTType(filenameExtension: "docx")!]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        busy = true
        state = "Reading template..."
        Task {
            var loadedTemplate = false
            do {
                let loaded = try await Task.detached { try DocxPictureSwap.load(url) }.value
                template = loaded
                templateURL = url
                selected = Set(loaded.pictures.map { $0.id })
                matches = [:]
                similarities = [:]
                state = "\(loaded.pictures.count) template pictures found."
                loadedTemplate = true
            } catch {
                state = "Could not read template."
                showError(error)
            }
            busy = false
            if loadedTemplate { suggestLocal() }
        }
    }

    private func suggestLocal() {
        guard let template = template else { return }
        let indices = selected.sorted()
        let originals = indices.map { template.pictures[$0].data }
        let screenshots = candidates
        busy = true
        state = "Matching pictures locally..."
        Task {
            do {
                let result = try await Task.detached {
                    try ImageHash.match(originals: originals, candidates: screenshots)
                }.value
                for (index, score) in result.enumerated() {
                    let id = indices[index]
                    similarities[id] = score
                    matches[id] = score.candidate
                }
                state = "\(result.count) local suggestions. Ties use the first candidate; review all matches before saving."
            } catch {
                state = "Could not match pictures locally."
                showError(error)
            }
            busy = false
        }
    }

    private func suggest() {
        guard let template = template else { return }
        let indices = selected.sorted()
        let key: String
        do {
            key = try DeepSeekCredentials.resolve(store: KeychainAPIKeyStore(),
                environmentKey: ProcessInfo.processInfo.environment["DEEPSEEK_API_KEY"])
        } catch { showError(error); return }
        let alert = NSAlert()
        alert.messageText = "Send pictures to DeepSeek?"
        alert.informativeText = "\(indices.count) selected template pictures and \(candidates.count) screenshots will be uploaded. They may contain sensitive information and usage may incur charges. Suggestions require your review."
        alert.alertStyle = .warning
        alert.addButton(withTitle: "Cancel")
        alert.addButton(withTitle: "Send")
        guard alert.runModal() == .alertSecondButtonReturn else { return }
        let originals = indices.map { template.pictures[$0].data }
        let screenshots = candidates
        busy = true
        state = "Requesting suggestions..."
        Task {
            do {
                let result = try await DeepSeekClient().matchImages(key: key, templateImages: originals, candidates: screenshots)
                for id in indices {
                    matches.removeValue(forKey: id)
                    similarities.removeValue(forKey: id)
                }
                for (index, candidate) in result { matches[indices[index]] = candidate }
                state = "\(result.count) suggestions received. Review them before saving."
            } catch {
                state = "Could not match pictures."
                showError(error)
            }
            busy = false
        }
    }

    private func save() {
        guard let template = template, let source = templateURL else { return }
        let alert = NSAlert()
        alert.messageText = "Replace \(matches.count) template pictures?"
        alert.informativeText = "Only the selected picture occurrences will be replaced. Review the selections before continuing."
        alert.addButton(withTitle: "Cancel")
        alert.addButton(withTitle: "Continue")
        guard alert.runModal() == .alertSecondButtonReturn else { return }
        let panel = NSSavePanel()
        panel.nameFieldStringValue = "Updated-" + source.lastPathComponent
        panel.allowedContentTypes = [UTType(filenameExtension: "docx")!]
        guard panel.runModal() == .OK, let destination = panel.url else { return }
        guard destination.standardizedFileURL.resolvingSymlinksInPath() != source.standardizedFileURL.resolvingSymlinksInPath() else {
            showError(ReportError.message("Choose a different file to keep the original template unchanged."))
            return
        }
        let replacements = selectedTemplateReplacements(matches: matches, selected: selected, candidates: candidates)
        busy = true
        state = "Saving updated document..."
        Task {
            do {
                try await Task.detached { try template.save(to: destination, replacements: replacements) }.value
                state = "Updated Word document saved."
                let alert = NSAlert()
                alert.messageText = "Open the saved Word document for editing?"
                alert.informativeText = "The document will open in the app associated with .docx files."
                alert.addButton(withTitle: "Open")
                alert.addButton(withTitle: "Not now")
                if alert.runModal() == .alertFirstButtonReturn && !NSWorkspace.shared.open(destination) {
                    state = "Could not open the saved document."
                    showError(ReportError.message("The saved document could not be opened."))
                }
            } catch {
                state = "Could not save document."
                showError(error)
            }
            busy = false
        }
    }

    private func showError(_ error: Error) {
        let alert = NSAlert()
        alert.messageText = "Replace Template Pictures"
        alert.informativeText = error.localizedDescription
        alert.alertStyle = .warning
        alert.runModal()
    }
}
