namespace SundialityCapture
{
    using System;
    using System.Collections.Generic;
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
        private readonly FlowLayoutPanel list;
        private readonly Label status;
        private readonly Button browse;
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
            Size = new Size(1000, 650);

            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(10), RowCount = 4, ColumnCount = 1 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            FlowLayoutPanel header = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            browse = new Button { Text = "Choose Word template...", AutoSize = true };
            browse.Click += ChooseTemplate;
            header.Controls.Add(browse);
            header.Controls.Add(new Label {
                Text = "Select template pictures for matching. Review or change every suggestion before saving.",
                AutoSize = true, Padding = new Padding(5, 8, 0, 0)
            });
            layout.Controls.Add(header, 0, 0);
            list = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            layout.Controls.Add(list, 0, 1);
            status = new Label { Text = "Choose a .docx template.", AutoSize = true };
            layout.Controls.Add(status, 0, 2);
            FlowLayoutPanel buttons = new FlowLayoutPanel { AutoSize = true };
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
            layout.Controls.Add(buttons, 0, 3);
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
                    status.Text = loaded.Pictures.Count + " template pictures found.";
                    loadedTemplate = true;
                }
                catch (Exception ex)
                {
                    if (template == null)
                    {
                        ClearRows();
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
                FlowLayoutPanel line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(4) };
                CheckBox include = new CheckBox { AutoSize = true, Checked = true, Margin = new Padding(4, 30, 4, 4) };
                include.CheckedChanged += delegate { UpdateButtons(); };
                line.Controls.Add(include);
                PictureBox original = new PictureBox { Size = new Size(120, 80), SizeMode = PictureBoxSizeMode.Zoom };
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
                line.Controls.Add(original);
                line.Controls.Add(new Label { Text = "Template " + (picture.Index + 1) + "\n" + picture.Part,
                    Size = new Size(140, 80), Padding = new Padding(5, 10, 0, 0) });
                ComboBox choice = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
                choice.Items.Add("Keep original");
                for (int i = 0; i < paths.Length; i++) choice.Items.Add((i + 1) + ": " + Path.GetFileName(paths[i]));
                choice.SelectedIndex = 0;
                line.Controls.Add(choice);
                PictureBox preview = new PictureBox { Size = new Size(120, 80), SizeMode = PictureBoxSizeMode.Zoom };
                choice.SelectedIndexChanged += delegate {
                    preview.Image = choice.SelectedIndex > 0 ? thumbnails[choice.SelectedIndex - 1] : null;
                    UpdateButtons();
                };
                line.Controls.Add(preview);
                Label similarity = new Label { AutoSize = true, Padding = new Padding(5, 10, 0, 0) };
                line.Controls.Add(similarity);
                list.Controls.Add(line);
                rows.Add(new Row { Picture = picture, Include = include, Choice = choice, Similarity = similarity });
            }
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

        private async void SaveDocument(object sender, EventArgs e)
        {
            Dictionary<int, byte[]> replacements = new Dictionary<int, byte[]>();
            foreach (Row row in rows)
                if (row.Choice.SelectedIndex > 0)
                    replacements.Add(row.Picture.Index, candidates[row.Choice.SelectedIndex - 1]);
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
                try
                {
                    await Task.Run(delegate { snapshot.Save(destination, replacements); });
                    status.Text = "Updated Word document saved.";
                }
                catch (Exception ex)
                {
                    status.Text = "Could not save document.";
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally { SetBusy(false); }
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
            suggestLocal.Enabled = !busy && rows.Any(r => r.Include.Checked);
            suggest.Enabled = !busy && rows.Any(r => r.Include.Checked);
            save.Enabled = !busy && rows.Any(r => r.Choice.SelectedIndex > 0);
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
                foreach (Image image in templateThumbnails) image.Dispose();
                foreach (Image image in thumbnails) image.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
