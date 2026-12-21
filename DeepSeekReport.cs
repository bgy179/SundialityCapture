namespace SundialityCapture
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.IO;
    using System.Net;
    using System.Text;
    using System.Threading.Tasks;
    using System.Web.Script.Serialization;
    using System.Windows.Forms;

    internal sealed class DeepSeekReportForm : Form
    {
        private readonly string[] images;
        private readonly TextBox template;
        private readonly TextBox instructions;
        private readonly TextBox report;
        private readonly Label state;
        private readonly Button generate;
        private readonly Button save;
        private bool generating;

        public DeepSeekReportForm(string[] images)
        {
            this.images = images;
            Text = "DeepSeek Report";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(650, 540);
            Size = new Size(800, 700);

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.Padding = new Padding(10);
            layout.ColumnCount = 2;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.RowCount = 8;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 75));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label selected = new Label();
            selected.Text = images.Length + " images selected (in thumbnail list order).";
            selected.AutoSize = true;
            layout.Controls.Add(selected, 0, 0);
            layout.SetColumnSpan(selected, 2);

            template = new TextBox();
            template.Dock = DockStyle.Fill;
            template.ReadOnly = true;
            layout.Controls.Add(template, 0, 1);
            Button browse = new Button();
            browse.Text = "Choose Word template";
            browse.AutoSize = true;
            browse.Click += delegate
            {
                using (OpenFileDialog dialog = new OpenFileDialog())
                {
                    dialog.Filter = "Word documents (*.docx;*.doc)|*.docx;*.doc";
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                        template.Text = dialog.FileName;
                }
            };
            layout.Controls.Add(browse, 1, 1);

            Label instructionLabel = new Label();
            instructionLabel.Text = "Report instructions (optional):";
            instructionLabel.AutoSize = true;
            layout.Controls.Add(instructionLabel, 0, 2);
            layout.SetColumnSpan(instructionLabel, 2);
            instructions = new TextBox();
            instructions.Multiline = true;
            instructions.ScrollBars = ScrollBars.Vertical;
            instructions.Dock = DockStyle.Fill;
            layout.Controls.Add(instructions, 0, 3);
            layout.SetColumnSpan(instructions, 2);

            Label resultLabel = new Label();
            resultLabel.Text = "Report text (no Word file or images are generated):";
            resultLabel.AutoSize = true;
            layout.Controls.Add(resultLabel, 0, 4);
            layout.SetColumnSpan(resultLabel, 2);
            report = new TextBox();
            report.Multiline = true;
            report.ScrollBars = ScrollBars.Both;
            report.WordWrap = false;
            report.Dock = DockStyle.Fill;
            layout.Controls.Add(report, 0, 5);
            layout.SetColumnSpan(report, 2);
            state = new Label();
            state.AutoSize = true;
            state.Text = "Ready.";
            layout.Controls.Add(state, 0, 6);
            layout.SetColumnSpan(state, 2);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.AutoSize = true;
            generate = new Button();
            generate.Text = "Generate";
            generate.AutoSize = true;
            generate.Click += GenerateReport;
            buttons.Controls.Add(generate);
            save = new Button();
            save.Text = "Save text...";
            save.AutoSize = true;
            save.Click += SaveReport;
            buttons.Controls.Add(save);
            layout.Controls.Add(buttons, 0, 7);
            layout.SetColumnSpan(buttons, 2);
            Controls.Add(layout);
        }

        private async void GenerateReport(object sender, EventArgs e)
        {
            string key = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
            if (String.IsNullOrWhiteSpace(key))
            {
                MessageBox.Show(this, "Set the DEEPSEEK_API_KEY environment variable and restart the application.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (String.IsNullOrWhiteSpace(template.Text))
            {
                MessageBox.Show(this, "Choose a Word template first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (MessageBox.Show(this,
                "Send the Word template, " + images.Length + " selected images and your instructions to DeepSeek? " +
                "The uploaded template is set to expire after one hour. Document parsing and model usage may incur charges.\n\n" +
                "The result is text only, not a Word document.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            string templatePath = template.Text;
            string prompt = instructions.Text;
            generating = true;
            generate.Enabled = false;
            state.Text = "Uploading and generating; this may take several minutes...";
            try
            {
                DeepSeekResult result = await Task.Run(delegate
                {
                    return DeepSeekClient.Generate(key, templatePath, images, prompt);
                });
                report.Text = result.Text;
                state.Text = result.FinishReason == "stop" ? "Report generated." :
                    "Response may be incomplete: " + result.FinishReason;
            }
            catch (Exception ex)
            {
                state.Text = "Report generation failed.";
                MessageBox.Show(this, "Could not generate the report:\n" + ex.Message,
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                generating = false;
                generate.Enabled = true;
            }
        }

        private void SaveReport(object sender, EventArgs e)
        {
            if (String.IsNullOrWhiteSpace(report.Text))
            {
                MessageBox.Show(this, "There is no report text to save.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Filter = "Text files (*.txt)|*.txt|Markdown files (*.md)|*.md";
                dialog.FileName = "DeepSeek-report.txt";
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                try
                {
                    File.WriteAllText(dialog.FileName, report.Text, new UTF8Encoding(true));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not save the report:\n" + ex.Message,
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (generating && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                MessageBox.Show(this, "Please wait for the request to finish.", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            base.OnFormClosing(e);
        }
    }

    internal sealed class DeepSeekResult
    {
        public string Text;
        public string FinishReason;
    }

    internal static class DeepSeekClient
    {
        private const long MaxBodyBytes = 48L * 1024 * 1024;
        private const long MaxImageBytes = 32L * 1024 * 1024;
        private const long MaxTemplateBytes = 100L * 1024 * 1024;
        private const string BaseUrl = "https://api.deepseek.com";

        public static DeepSeekResult Generate(string key, string templatePath, string[] paths, string instructions)
        {
            if (paths.Length == 0 || paths.Length > 600)
                throw new InvalidOperationException("Select between 1 and 600 images.");
            FileInfo template = new FileInfo(templatePath);
            if (!template.Exists || template.Length == 0 || template.Length > MaxTemplateBytes)
                throw new InvalidOperationException("The template must exist and be between 1 byte and 100 MiB.");

            List<object> blocks = new List<object>();
            blocks.Add(new Dictionary<string, object> {
                { "type", "text" },
                { "text", "请根据提供的 Word 模板和按顺序排列的图片生成报告文字。按照模板组织内容，" +
                    "说明图片应放置的位置；不要声称已生成 Word 文件或已插入图片。不得编造图片中无法确认的信息。\n" +
                    "用户要求：\n" + instructions }
            });
            long encodedSize = Encoding.UTF8.GetByteCount(instructions);
            for (int i = 0; i < paths.Length; i++)
            {
                FileInfo info = new FileInfo(paths[i]);
                if (!info.Exists || info.Length == 0 || info.Length > MaxImageBytes)
                    throw new InvalidOperationException("Image is missing, empty, or larger than 32 MiB: " + paths[i]);
                encodedSize += ((info.Length + 2) / 3) * 4;
                if (encodedSize > MaxBodyBytes)
                    throw new InvalidOperationException("The selected images exceed the 48 MiB request limit after encoding.");
                byte[] data = File.ReadAllBytes(paths[i]);
                if (data.Length == 0 || data.Length > MaxImageBytes)
                    throw new InvalidOperationException("Image is empty or larger than 32 MiB: " + paths[i]);
                encodedSize += ((data.LongLength + 2) / 3) * 4 - ((info.Length + 2) / 3) * 4;
                if (encodedSize > MaxBodyBytes)
                    throw new InvalidOperationException("The selected images exceed the 48 MiB request limit after encoding.");
                using (MemoryStream stream = new MemoryStream(data))
                using (Image image = Image.FromStream(stream))
                {
                    int maxDimension = paths.Length >= 15 ? 4096 : 8192;
                    if (image.Width > maxDimension || image.Height > maxDimension)
                        throw new InvalidOperationException("Image dimensions exceed " + maxDimension + " pixels: " + paths[i]);
                }
                blocks.Add(new Dictionary<string, object> { { "type", "text" }, { "text", "图片 " + (i + 1) } });
                blocks.Add(new Dictionary<string, object> {
                    { "type", "image_url" },
                    { "image_url", new Dictionary<string, object> { { "url", "data:image/png;base64," + Convert.ToBase64String(data) } } }
                });
            }
            JavaScriptSerializer serializer = CreateSerializer();
            Dictionary<string, object> fileBlock = new Dictionary<string, object> {
                { "type", "file" }, { "file_id", new string('x', 512) }
            };
            blocks.Insert(0, fileBlock);
            Dictionary<string, object> body = new Dictionary<string, object> {
                { "model", "deepseek-flash" },
                { "thinking", new Dictionary<string, object> { { "type", "disabled" } } },
                { "messages", new object[] { new Dictionary<string, object> { { "role", "user" }, { "content", blocks } } } }
            };
            string json = serializer.Serialize(body);
            if (Encoding.UTF8.GetByteCount(json) > MaxBodyBytes)
                throw new InvalidOperationException("The request exceeds DeepSeek's 48 MiB limit.");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            fileBlock["file_id"] = UploadTemplate(key, templatePath);
            json = serializer.Serialize(body);
            byte[] requestBody = Encoding.UTF8.GetBytes(json);
            if (requestBody.LongLength > MaxBodyBytes)
                throw new InvalidOperationException("The request exceeds DeepSeek's 48 MiB limit.");
            HttpWebRequest request = CreateRequest("/chat/completions", key, "application/json");
            request.ContentLength = requestBody.Length;
            using (Stream stream = request.GetRequestStream())
                stream.Write(requestBody, 0, requestBody.Length);
            Dictionary<string, object> response = ParseObject(ReadResponse(request), serializer);
            object[] choices = response.ContainsKey("choices") ? response["choices"] as object[] : null;
            if (choices == null || choices.Length == 0)
                throw new InvalidOperationException("DeepSeek returned no report.");
            Dictionary<string, object> choice = choices[0] as Dictionary<string, object>;
            Dictionary<string, object> message = choice != null && choice.ContainsKey("message") ?
                choice["message"] as Dictionary<string, object> : null;
            string text = message != null && message.ContainsKey("content") ? message["content"] as string : null;
            if (String.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException("DeepSeek returned an empty report.");
            string reason = choice.ContainsKey("finish_reason") ? choice["finish_reason"] as string : null;
            return new DeepSeekResult { Text = text, FinishReason = reason ?? "unknown" };
        }

        private static string UploadTemplate(string key, string path)
        {
            string boundary = "----Sundiality" + Guid.NewGuid().ToString("N");
            HttpWebRequest request = CreateRequest("/files", key, "multipart/form-data; boundary=" + boundary);
            string fileName = String.Equals(Path.GetExtension(path), ".doc", StringComparison.OrdinalIgnoreCase) ?
                "template.doc" : "template.docx";
            byte[] prefix = Encoding.UTF8.GetBytes(
                "--" + boundary + "\r\nContent-Disposition: form-data; name=\"purpose\"\r\n\r\nrich_layout_recognition\r\n" +
                "--" + boundary + "\r\nContent-Disposition: form-data; name=\"expires_after[anchor]\"\r\n\r\ncreated_at\r\n" +
                "--" + boundary + "\r\nContent-Disposition: form-data; name=\"expires_after[seconds]\"\r\n\r\n3600\r\n" +
                "--" + boundary + "\r\nContent-Disposition: form-data; name=\"file\"; filename=\"" + fileName + "\"\r\n" +
                "Content-Type: application/octet-stream\r\n\r\n");
            byte[] suffix = Encoding.ASCII.GetBytes("\r\n--" + boundary + "--\r\n");
            using (FileStream file = File.OpenRead(path))
            {
                if (file.Length == 0 || file.Length > MaxTemplateBytes)
                    throw new InvalidOperationException("The template must be between 1 byte and 100 MiB.");
                request.ContentLength = prefix.Length + file.Length + suffix.Length;
                using (Stream stream = request.GetRequestStream())
                {
                    stream.Write(prefix, 0, prefix.Length);
                    file.CopyTo(stream);
                    stream.Write(suffix, 0, suffix.Length);
                }
            }
            Dictionary<string, object> response = ParseObject(ReadResponse(request), CreateSerializer());
            string id = response.ContainsKey("id") ? response["id"] as string : null;
            if (String.IsNullOrWhiteSpace(id))
                throw new InvalidOperationException("DeepSeek did not return a template file ID.");
            return id;
        }

        private static HttpWebRequest CreateRequest(string path, string key, string contentType)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(BaseUrl + path);
            request.Method = "POST";
            request.ContentType = contentType;
            request.Headers[HttpRequestHeader.Authorization] = "Bearer " + key;
            request.Timeout = 300000;
            request.ReadWriteTimeout = 300000;
            request.AllowAutoRedirect = false;
            return request;
        }

        private static string ReadResponse(HttpWebRequest request)
        {
            try
            {
                using (WebResponse response = request.GetResponse())
                using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                    return reader.ReadToEnd();
            }
            catch (WebException ex)
            {
                HttpWebResponse response = ex.Response as HttpWebResponse;
                if (response == null)
                    throw new InvalidOperationException("DeepSeek request failed: " + ex.Message, ex);
                using (response)
                    throw new InvalidOperationException("DeepSeek request failed with HTTP " +
                        (int)response.StatusCode + " (" + response.StatusDescription + ").", ex);
            }
        }

        private static JavaScriptSerializer CreateSerializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = (int)MaxBodyBytes };
        }

        private static Dictionary<string, object> ParseObject(string json, JavaScriptSerializer serializer)
        {
            Dictionary<string, object> result = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (result == null)
                throw new InvalidOperationException("DeepSeek returned an invalid response.");
            return result;
        }
    }
}
