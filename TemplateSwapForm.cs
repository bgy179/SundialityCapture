namespace SundialityCapture
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    internal sealed class TemplateSwapForm : Form
    {
        private sealed class Row
        {
            public DocxPicture Picture;
            public CheckBox Include;
            public ComboBox Choice;
            public Label Similarity;
        }

        private readonly string[] paths;
        private readonly byte[][] candidates;
        private readonly List<Image> thumbnails = new List<Image>();
        private readonly List<Image> templateThumbnails = new List<Image>();
        private readonly List<Row> rows = new List<Row>();
        private readonly ToolTip choiceToolTip = new ToolTip();
        private readonly Font headingFont;
        private readonly Font sectionFont;
        private readonly FlowLayoutPanel list;
        private readonly Label status;
        private readonly Label templateName;
        private readonly Button browse;
        private readonly Button selectAll;
        private readonly Button clearSelection;
        private readonly Button suggest;
        private readonly Button suggestLocal;
        private readonly Button save;
        private DocxPictureSwap template;
        private string templatePath;
        private bool busy;

        public TemplateSwapForm(string[] paths)
        {
            this.paths = paths;
            candidates = new byte[paths.Length][];
            try
            {
                for (int i = 0; i < paths.Length; i++)
                {
                    FileInfo file = new FileInfo(paths[i]);
                    if (!file.Exists || file.Length == 0 || file.Length > 32L * 1024 * 1024)
                        throw new InvalidOperationException("Could not read PNG screenshot: " + paths[i]);
                    candidates[i] = File.ReadAllBytes(paths[i]);
                    using (MemoryStream input = new MemoryStream(candidates[i]))
                    using (Image image = Image.FromStream(input))
                    {
                        if (image.RawFormat.Guid != ImageFormat.Png.Guid || candidates[i].Length > 32L * 1024 * 1024)
                            throw new InvalidOperationException("Could not read PNG screenshot: " + paths[i]);
                        thumbnails.Add(CreateThumbnail(image));
                    }
                }
            }
            catch
            {
                foreach (Image image in thumbnails) image.Dispose();
                throw;
            }
            Text = "Replace Template Pictures";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(850, 500);
            Size = new Size(1100, 720);
            Font = SystemFonts.MessageBoxFont;
            BackColor = SystemColors.Control;
            headingFont = new Font(Font.FontFamily, 15, FontStyle.Bold);
            sectionFont = new Font(Font, FontStyle.Bold);

            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), RowCount = 5, ColumnCount = 1 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            FlowLayoutPanel header = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, 0, 12) };
            header.Controls.Add(new Label { Text = "Replace template pictures", Font = headingFont,
                AutoSize = true, Margin = new Padding(0, 0, 0, 5) });
            header.Controls.Add(new Label {
                Text = "Select pictures to include, then review their suggested replacements before saving.",
                AutoSize = true, Margin = new Padding(0, 0, 0, 10)
            });
            FlowLayoutPanel templateBar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            browse = new Button { Text = "Choose Word template...", AutoSize = true };
            browse.Click += ChooseTemplate;
            templateBar.Controls.Add(browse);
            templateName = new Label { Text = "No template selected", AutoEllipsis = true,
                Size = new Size(500, 28), TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(8, 3, 0, 0) };
            templateBar.Controls.Add(templateName);
            header.Controls.Add(templateBar);
            layout.Controls.Add(header, 0, 0);
            FlowLayoutPanel selectionButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 6), WrapContents = false };
            selectionButtons.Controls.Add(new Label { Text = "Template pictures", Font = sectionFont,
                AutoSize = true, Padding = new Padding(0, 7, 12, 0) });
            selectAll = new Button { Text = "Select all", AutoSize = true };
            selectAll.Click += delegate { SetAllSelected(true); };
            clearSelection = new Button { Text = "Deselect all", AutoSize = true };
            clearSelection.Click += delegate { SetAllSelected(false); };
            selectionButtons.Controls.Add(selectAll);
            selectionButtons.Controls.Add(clearSelection);
            layout.Controls.Add(selectionButtons, 0, 1);
            list = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, Margin = Padding.Empty };
            layout.Controls.Add(list, 0, 2);
            status = new Label { Text = "Choose a .docx template.", AutoSize = true, Margin = new Padding(0, 10, 0, 8) };
            layout.Controls.Add(status, 0, 3);
            FlowLayoutPanel buttons = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
            suggestLocal = new Button { Text = "Suggest matches locally", AutoSize = true };
            suggestLocal.Click += SuggestLocal;
            suggest = new Button { Text = "Suggest matches with DeepSeek", AutoSize = true };
            suggest.Click += Suggest;
            save = new Button { Text = "Save replaced Word...", AutoSize = true };
            save.Click += SaveDocument;
            Button close = new Button { Text = "Close", AutoSize = true };
            close.Click += delegate { Close(); };
            buttons.Controls.Add(suggestLocal);
            buttons.Controls.Add(suggest);
            buttons.Controls.Add(save);
            buttons.Controls.Add(close);
            layout.Controls.Add(buttons, 0, 4);
            Controls.Add(layout);
            AcceptButton = suggestLocal;
            UpdateButtons();
        }

        private static Image CreateThumbnail(Image image)
        {
            double scale = Math.Min(120.0 / image.Width, 80.0 / image.Height);
            int width = Math.Max(1, (int)Math.Round(image.Width * scale));
            int height = Math.Max(1, (int)Math.Round(image.Height * scale));
            return new Bitmap(image, new Size(width, height));
        }

        private async void ChooseTemplate(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Filter = "Word documents (*.docx)|*.docx";
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                string path = dialog.FileName;
                SetBusy(true);
                status.Text = "Reading template...";
                bool loadedTemplate = false;
                try
                {
                    DocxPictureSwap loaded = await Task.Run(delegate { return DocxPictureSwap.Load(path); });
                    template = null;
                    templatePath = null;
                    SetTemplate(loaded);
                    template = loaded;
                    templatePath = path;
                    templateName.Text = Path.GetFileName(path);
                    choiceToolTip.SetToolTip(templateName, path);
                    status.Text = loaded.Pictures.Count + " template pictures found.";
                    loadedTemplate = true;
                }
                catch (Exception ex)
                {
                    if (template == null)
                    {
                        ClearRows();
                        templateName.Text = "No template selected";
                        choiceToolTip.SetToolTip(templateName, null);
                    }
                    status.Text = "Could not read template.";
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally { SetBusy(false); }
                if (loadedTemplate) SuggestLocal(this, EventArgs.Empty);
            }
        }

        private void SetTemplate(DocxPictureSwap loaded)
        {
            ClearRows();
            foreach (DocxPicture picture in loaded.Pictures)
            {
                FlowLayoutPanel line = new FlowLayoutPanel { AutoSize = true, WrapContents = false,
                    BackColor = SystemColors.Window, BorderStyle = BorderStyle.FixedSingle,
                    Padding = new Padding(10), Margin = new Padding(0, 0, 0, 8) };
                CheckBox include = new CheckBox { AutoSize = true, Checked = true, Margin = new Padding(4, 35, 8, 4) };
                include.CheckedChanged += delegate { UpdateButtons(); };
                line.Controls.Add(include);
                FlowLayoutPanel originalColumn = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown,
                    WrapContents = false, Margin = new Padding(0, 0, 8, 0) };
                originalColumn.Controls.Add(new Label { Text = "Original", AutoSize = true, Font = sectionFont });
                PictureBox original = new PictureBox { Size = new Size(120, 80), SizeMode = PictureBoxSizeMode.Zoom,
                    BackColor = SystemColors.ControlLight, Margin = new Padding(0, 5, 0, 0) };
                try
                {
                    using (MemoryStream input = new MemoryStream(picture.Data))
                    using (Image image = Image.FromStream(input))
                    {
                        Image thumbnail = CreateThumbnail(image);
                        templateThumbnails.Add(thumbnail);
                        original.Image = thumbnail;
                    }
                }
                catch (ArgumentException)
                {
                    original.BackColor = Color.LightGray;
                    original.Controls.Add(new Label { Text = "Unsupported image", AutoSize = true });
                }
                originalColumn.Controls.Add(original);
                line.Controls.Add(originalColumn);
                line.Controls.Add(new Label { Text = "Template " + (picture.Index + 1) + "\n" + picture.Part,
                    Size = new Size(140, 80), Padding = new Padding(5, 28, 0, 0) });
                FlowLayoutPanel previewColumn = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown,
                    WrapContents = false, Margin = new Padding(0, 0, 12, 0) };
                previewColumn.Controls.Add(new Label { Text = "Replacement preview", AutoSize = true, Font = sectionFont });
                PictureBox preview = new PictureBox { Size = new Size(120, 80), SizeMode = PictureBoxSizeMode.Zoom,
                    BackColor = SystemColors.ControlLight, Margin = new Padding(0, 5, 0, 0) };
                previewColumn.Controls.Add(preview);
                line.Controls.Add(previewColumn);
                FlowLayoutPanel choiceColumn = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown,
                    WrapContents = false, Margin = Padding.Empty };
                choiceColumn.Controls.Add(new Label { Text = "Replacement", AutoSize = true, Font = sectionFont });
                ComboBox choice = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360 };
                choice.Font = Font;
                choice.Items.Add("Keep original");
                for (int i = 0; i < paths.Length; i++) choice.Items.Add((i + 1) + ": " + Path.GetFileName(paths[i]));
                int textWidth = choice.Items.Cast<object>().Max(item =>
                    TextRenderer.MeasureText(choice.GetItemText(item), choice.Font).Width);
                choice.Width = Math.Max(choice.Width, Math.Min(Screen.FromControl(this).WorkingArea.Width,
                    textWidth + SystemInformation.VerticalScrollBarWidth + 8));
                Action sizeDropDown = delegate {
                    choice.DropDownWidth = Math.Max(choice.Width, Math.Min(Screen.FromControl(choice).WorkingArea.Width,
                        textWidth + SystemInformation.VerticalScrollBarWidth + 8));
                };
                sizeDropDown();
                choice.DropDown += delegate { sizeDropDown(); };
                choice.SelectedIndex = 0;
                choiceColumn.Controls.Add(choice);
                choice.SelectedIndexChanged += delegate {
                    preview.Image = choice.SelectedIndex > 0 ? thumbnails[choice.SelectedIndex - 1] : null;
                    choiceToolTip.SetToolTip(choice, choice.SelectedIndex > 0 ? choice.GetItemText(choice.SelectedItem) : null);
                    UpdateButtons();
                };
                Label similarity = new Label { AutoSize = true, Margin = new Padding(3, 6, 0, 0) };
                choiceColumn.Controls.Add(similarity);
                line.Controls.Add(choiceColumn);
                list.Controls.Add(line);
                rows.Add(new Row { Picture = picture, Include = include, Choice = choice, Similarity = similarity });
            }
            UpdateButtons();
        }

        private void SetAllSelected(bool selected)
        {
            foreach (Row row in rows) row.Include.Checked = selected;
        }

        private void ClearRows()
        {
            while (list.Controls.Count > 0) list.Controls[0].Dispose();
            rows.Clear();
            foreach (Image image in templateThumbnails) image.Dispose();
            templateThumbnails.Clear();
        }

        private async void SuggestLocal(object sender, EventArgs e)
        {
            List<Row> selected = rows.Where(r => r.Include.Checked).ToList();
            if (selected.Count == 0) return;
            byte[][] originals = selected.Select(r => r.Picture.Data).ToArray();
            SetBusy(true);
            status.Text = "Matching pictures locally...";
            try
            {
                ImageHashMatch[] result = await Task.Run(delegate { return ImageHash.Match(originals, candidates); });
                for (int i = 0; i < selected.Count; i++)
                {
                    ImageHashMatch match = result[i];
                    selected[i].Choice.SelectedIndex = match.Candidate + 1;
                    selected[i].Similarity.Text = "Closest #" + (match.Candidate + 1) + ": " +
                        ((64 - match.Distance) * 100 / 64) + "%\n" + match.Distance + "/64" +
                        (match.Tied ? " (tie)" : "");
                }
                status.Text = result.Length + " local suggestions. Ties use the first candidate; review all matches before saving.";
            }
            catch (Exception ex)
            {
                status.Text = "Could not match pictures locally.";
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { SetBusy(false); }
        }

        private async void Suggest(object sender, EventArgs e)
        {
            List<Row> selected = rows.Where(r => r.Include.Checked).ToList();
            if (selected.Count == 0) return;
            string key;
            try { key = new DeepSeekSettingsStore().Resolve(Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY")); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            if (MessageBox.Show(this, selected.Count + " selected template pictures and " + candidates.Length +
                " screenshots will be uploaded to DeepSeek. They may contain sensitive information and usage may incur charges. " +
                "Suggestions require your review.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            byte[][] originals = selected.Select(r => r.Picture.Data).ToArray();
            SetBusy(true);
            status.Text = "Requesting suggestions...";
            try
            {
                Dictionary<int, int> result = await Task.Run(delegate { return DeepSeekClient.MatchImages(key, originals, candidates); });
                foreach (Row row in selected) { row.Choice.SelectedIndex = 0; row.Similarity.Text = ""; }
                foreach (KeyValuePair<int, int> match in result) selected[match.Key].Choice.SelectedIndex = match.Value + 1;
                status.Text = result.Count + " suggestions received. Review them before saving.";
            }
            catch (Exception ex)
            {
                status.Text = "Could not match pictures.";
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { SetBusy(false); }
        }

        private Dictionary<int, byte[]> BuildReplacements()
        {
            Dictionary<int, byte[]> replacements = new Dictionary<int, byte[]>();
            foreach (Row row in rows)
                if (row.Include.Checked && row.Choice.SelectedIndex > 0)
                    replacements.Add(row.Picture.Index, candidates[row.Choice.SelectedIndex - 1]);
            return replacements;
        }

        private async void SaveDocument(object sender, EventArgs e)
        {
            Dictionary<int, byte[]> replacements = BuildReplacements();
            if (replacements.Count == 0) return;
            if (MessageBox.Show(this, "Replace " + replacements.Count +
                " template pictures? Review the selections before continuing.", Text, MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Filter = "Word documents (*.docx)|*.docx";
                dialog.FileName = "Updated-" + Path.GetFileName(templatePath);
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                string destination = Path.GetFullPath(dialog.FileName);
                if (String.Equals(destination, Path.GetFullPath(templatePath), StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(this, "Choose a different file to keep the original template unchanged.", Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                DocxPictureSwap snapshot = template;
                SetBusy(true);
                status.Text = "Saving updated document...";
                bool saved = false;
                try
                {
                    await Task.Run(delegate { snapshot.Save(destination, replacements); });
                    status.Text = "Updated Word document saved.";
                    saved = true;
                }
                catch (Exception ex)
                {
                    status.Text = "Could not save document.";
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally { SetBusy(false); }
                if (!saved || MessageBox.Show(this, "Open the saved Word document for editing?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
                try
                {
                    Process.Start(new ProcessStartInfo(destination) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    status.Text = "Could not open the saved document.";
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void SetBusy(bool value)
        {
            busy = value;
            list.Enabled = !value;
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            browse.Enabled = !busy;
            selectAll.Enabled = !busy && rows.Any(r => !r.Include.Checked);
            clearSelection.Enabled = !busy && rows.Any(r => r.Include.Checked);
            suggestLocal.Enabled = !busy && rows.Any(r => r.Include.Checked);
            suggest.Enabled = !busy && rows.Any(r => r.Include.Checked);
            save.Enabled = !busy && rows.Any(r => r.Include.Checked && r.Choice.SelectedIndex > 0);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (busy && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                MessageBox.Show(this, "Please wait for the operation to finish.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                choiceToolTip.Dispose();
                headingFont.Dispose();
                sectionFont.Dispose();
                foreach (Image image in templateThumbnails) image.Dispose();
                foreach (Image image in thumbnails) image.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
