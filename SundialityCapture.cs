using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SundialityCapture
{
    public static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetConsoleWindow();

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

        public static void Run()
        {
            Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID("Sundiality.Capture"));
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            IntPtr console = GetConsoleWindow();
            bool restoreConsole = console != IntPtr.Zero && IsWindowVisible(console);
            try
            {
                if (restoreConsole)
                    ShowWindow(console, 0);
                Application.Run(new MainForm());
            }
            finally
            {
                if (restoreConsole)
                    ShowWindow(console, 5);
            }
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly string saveDirectory;
        private readonly ListView screenshots;
        private readonly ImageList thumbnails;
        private readonly List<Image> thumbnailImages = new List<Image>();
        private readonly Label status;
        private readonly Timer captureTimer;
        private readonly Icon appIcon;
        private readonly Font headingFont;
        private readonly Font sectionFont;
        private bool captureFullScreen;
        private FormWindowState captureWindowState;
        private Rectangle captureWindowBounds;

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);

        public MainForm()
        {
            string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (String.IsNullOrEmpty(pictures))
                throw new InvalidOperationException("Could not find the system Pictures folder.");
            saveDirectory = Path.Combine(pictures, "SundialityCapture");

            Text = "Sundiality Capture";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(640, 520);
            Size = new Size(1000, 700);
            Font = SystemFonts.MessageBoxFont;
            BackColor = SystemColors.Control;
            headingFont = new Font(Font.FontFamily, 15, FontStyle.Bold);
            sectionFont = new Font(Font, FontStyle.Bold);

            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16),
                RowCount = 6, ColumnCount = 1 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            FlowLayoutPanel header = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, 0, 12) };
            header.Controls.Add(new Label { Text = "Sundiality Capture", Font = headingFont,
                AutoSize = true, Margin = new Padding(0, 0, 0, 5) });
            header.Controls.Add(new Label { Text = "Capture your screen, then organize or use screenshots in a report.",
                AutoSize = true, Margin = Padding.Empty });
            layout.Controls.Add(header, 0, 0);

            FlowLayoutPanel captureActions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 6) };
            captureActions.Controls.Add(new Label { Text = "Capture", Font = sectionFont,
                AutoSize = true, Padding = new Padding(0, 7, 12, 0) });

            Button regionButton = new Button();
            regionButton.Text = "Region Capture";
            regionButton.AutoSize = true;
            regionButton.Click += delegate { BeginCapture(false); };
            captureActions.Controls.Add(regionButton);

            Button fullButton = new Button();
            fullButton.Text = "Full Screen";
            fullButton.AutoSize = true;
            fullButton.Click += delegate { BeginCapture(true); };
            captureActions.Controls.Add(fullButton);

            Button folderButton = new Button();
            folderButton.Text = "Open Save Folder";
            folderButton.AutoSize = true;
            folderButton.Click += delegate { OpenFolder(); };
            captureActions.Controls.Add(folderButton);
            layout.Controls.Add(captureActions, 0, 1);

            FlowLayoutPanel imageActions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 12) };
            imageActions.Controls.Add(new Label { Text = "Manage & create", Font = sectionFont, UseMnemonic = false,
                AutoSize = true, Padding = new Padding(0, 7, 12, 0) });

            Button renameButton = new Button();
            renameButton.Text = "Rename";
            renameButton.AutoSize = true;
            renameButton.Enabled = false;
            renameButton.Click += delegate
            {
                if (screenshots.SelectedItems.Count == 0)
                    return;
                screenshots.Focus();
                screenshots.SelectedItems[0].BeginEdit();
            };
            imageActions.Controls.Add(renameButton);

            Button deleteButton = new Button();
            deleteButton.Text = "Delete";
            deleteButton.AutoSize = true;
            deleteButton.Enabled = false;
            deleteButton.Click += delegate { DeleteSelectedScreenshot(); };
            imageActions.Controls.Add(deleteButton);

            Button reportButton = new Button();
            reportButton.Text = "DeepSeek Report";
            reportButton.AutoSize = true;
            reportButton.Enabled = false;
            reportButton.Click += delegate
            {
                List<string> paths = new List<string>();
                foreach (ListViewItem item in screenshots.SelectedItems)
                    paths.Add((string)item.Tag);
                using (DeepSeekReportForm report = new DeepSeekReportForm(paths.ToArray()))
                    report.ShowDialog(this);
            };
            imageActions.Controls.Add(reportButton);

            Button replaceButton = new Button();
            replaceButton.Text = "Replace Template Pictures";
            replaceButton.AutoSize = true;
            replaceButton.Enabled = false;
            replaceButton.Click += delegate
            {
                List<string> paths = new List<string>();
                foreach (ListViewItem item in screenshots.SelectedItems)
                    paths.Add((string)item.Tag);
                try
                {
                    using (TemplateSwapForm form = new TemplateSwapForm(paths.ToArray()))
                        form.ShowDialog(this);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not open picture replacement:\n" + ex.Message,
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            imageActions.Controls.Add(replaceButton);

            Button settingsButton = new Button();
            settingsButton.Text = "DeepSeek Settings";
            settingsButton.AutoSize = true;
            settingsButton.Click += delegate
            {
                using (DeepSeekSettingsForm settings = new DeepSeekSettingsForm())
                    settings.ShowDialog(this);
            };
            imageActions.Controls.Add(settingsButton);
            layout.Controls.Add(imageActions, 0, 2);

            FlowLayoutPanel galleryHeader = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
            galleryHeader.Controls.Add(new Label { Text = "Session screenshots", Font = sectionFont,
                AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
            galleryHeader.Controls.Add(new Label {
                Text = "Ctrl/Shift-click to select images; double-click a name to rename or image to open.",
                AutoSize = true, Margin = Padding.Empty
            });
            layout.Controls.Add(galleryHeader, 0, 3);

            thumbnails = new ImageList();
            thumbnails.ImageSize = new Size(180, 110);
            thumbnails.ColorDepth = ColorDepth.Depth32Bit;

            screenshots = new ListView();
            screenshots.Dock = DockStyle.Fill;
            screenshots.View = View.LargeIcon;
            screenshots.LargeImageList = thumbnails;
            screenshots.MultiSelect = true;
            screenshots.LabelEdit = true;
            screenshots.HideSelection = false;
            screenshots.Margin = Padding.Empty;
            screenshots.SelectedIndexChanged += delegate
            {
                renameButton.Enabled = screenshots.SelectedItems.Count == 1;
                deleteButton.Enabled = screenshots.SelectedItems.Count == 1;
                reportButton.Enabled = screenshots.SelectedItems.Count > 0;
                replaceButton.Enabled = screenshots.SelectedItems.Count > 0;
            };
            screenshots.AfterLabelEdit += RenameScreenshot;
            screenshots.MouseDoubleClick += ScreenshotMouseDoubleClick;
            layout.Controls.Add(screenshots, 0, 4);

            status = new Label();
            status.AutoSize = true;
            status.Margin = new Padding(0, 10, 0, 0);
            status.Text = "Captures this session: 0\nSave location: " + saveDirectory;
            layout.Controls.Add(status, 0, 5);
            Controls.Add(layout);

            captureTimer = new Timer();
            captureTimer.Interval = 350;
            captureTimer.Tick += CaptureTimerTick;

            appIcon = CreateAppIcon();
            Icon = appIcon;
        }

        private static Icon CreateAppIcon()
        {
            using (Bitmap bitmap = new Bitmap(64, 64, PixelFormat.Format32bppArgb))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            using (Brush background = new SolidBrush(Color.FromArgb(32, 102, 171)))
            using (Brush camera = new SolidBrush(Color.White))
            using (Brush lens = new SolidBrush(Color.FromArgb(32, 102, 171)))
            using (Brush sun = new SolidBrush(Color.FromArgb(255, 190, 60)))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.Clear(Color.Transparent);
                graphics.FillEllipse(background, 2, 2, 60, 60);
                graphics.FillPolygon(camera, new Point[] {
                    new Point(22, 18), new Point(27, 13), new Point(37, 13), new Point(42, 18)
                });
                graphics.FillRectangle(camera, 12, 19, 40, 29);
                graphics.FillEllipse(lens, 22, 23, 20, 20);
                graphics.FillEllipse(sun, 27, 28, 10, 10);

                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (Icon icon = System.Drawing.Icon.FromHandle(handle))
                        return (Icon)icon.Clone();
                }
                finally
                {
                    DestroyIcon(handle);
                }
            }
        }

        private void BeginCapture(bool fullScreen)
        {
            captureFullScreen = fullScreen;
            captureWindowState = WindowState;
            captureWindowBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            Hide();
            captureTimer.Start();
        }

        private void RestoreCaptureWindowPlacement()
        {
            WindowState = FormWindowState.Normal;
            Bounds = captureWindowBounds;
            WindowState = captureWindowState;
        }

        private void CaptureTimerTick(object sender, EventArgs e)
        {
            captureTimer.Stop();
            try
            {
                Rectangle desktop = SystemInformation.VirtualScreen;
                using (Bitmap screen = new Bitmap(desktop.Width, desktop.Height, PixelFormat.Format32bppArgb))
                {
                    using (Graphics graphics = Graphics.FromImage(screen))
                        graphics.CopyFromScreen(desktop.Location, Point.Empty, desktop.Size, CopyPixelOperation.SourceCopy);

                    if (!captureFullScreen)
                    {
                        using (SelectionForm selector = new SelectionForm(screen, desktop))
                        {
                            if (selector.ShowDialog() != DialogResult.OK)
                                return;
                            if (selector.IsClick)
                            {
                                using (Bitmap terminal = TerminalCapture.Capture(selector.ClickPosition))
                                using (TerminalPreviewForm preview = new TerminalPreviewForm(terminal))
                                {
                                    if (preview.ShowDialog() == DialogResult.OK)
                                    {
                                        using (Bitmap cropped = terminal.Clone(preview.Selection, PixelFormat.Format32bppArgb))
                                            SaveScreenshot(cropped);
                                    }
                                }
                                return;
                            }
                            using (Bitmap captured = screen.Clone(selector.Selection, PixelFormat.Format32bppArgb))
                                SaveScreenshot(captured);
                        }
                    }
                    else
                    {
                        using (Bitmap captured = screen.Clone(new Rectangle(Point.Empty, desktop.Size), PixelFormat.Format32bppArgb))
                            SaveScreenshot(captured);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                status.Text = "Terminal capture cancelled.\nSave location: " + saveDirectory;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Capture or save failed:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                RestoreCaptureWindowPlacement();
                Show();
                Activate();
            }
        }

        private void SaveScreenshot(Bitmap image)
        {
            Directory.CreateDirectory(saveDirectory);
            string fileName = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" +
                Guid.NewGuid().ToString("N").Substring(0, 8) + ".png";
            string path = Path.Combine(saveDirectory, fileName);
            using (FileStream stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                image.Save(stream, ImageFormat.Png);

            try
            {
                Image thumbnail = CreateThumbnail(image);
                thumbnailImages.Add(thumbnail);
                thumbnails.Images.Add(thumbnail);
                ListViewItem item = new ListViewItem(fileName, thumbnails.Images.Count - 1);
                item.Tag = path;
                screenshots.Items.Insert(0, item);
                UpdateStatus();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("The image was saved to " + path + ", but could not be added to the list: " + ex.Message, ex);
            }
        }

        private static Bitmap CreateThumbnail(Image image)
        {
            Bitmap thumbnail = new Bitmap(180, 110);
            using (Graphics graphics = Graphics.FromImage(thumbnail))
            {
                graphics.Clear(Color.WhiteSmoke);
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                double scale = Math.Min(180.0 / image.Width, 110.0 / image.Height);
                int width = Math.Max(1, (int)Math.Round(image.Width * scale));
                int height = Math.Max(1, (int)Math.Round(image.Height * scale));
                graphics.DrawImage(image, (180 - width) / 2, (110 - height) / 2, width, height);
            }
            return thumbnail;
        }

        private void OpenFolder()
        {
            try
            {
                Directory.CreateDirectory(saveDirectory);
                Process.Start(new ProcessStartInfo(saveDirectory) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open the save folder:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ScreenshotMouseDoubleClick(object sender, MouseEventArgs e)
        {
            ListViewHitTestInfo hit = screenshots.HitTest(e.Location);
            if (hit.Item == null)
                return;

            if ((hit.Location & ListViewHitTestLocations.Label) != 0)
            {
                hit.Item.BeginEdit();
            }
            else if ((hit.Location & ListViewHitTestLocations.Image) != 0)
            {
                OpenScreenshot(hit.Item);
            }
        }

        private void OpenScreenshot(ListViewItem item)
        {
            try
            {
                string path = (string)item.Tag;
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open the image:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RenameScreenshot(object sender, LabelEditEventArgs e)
        {
            if (e.Label == null)
                return;

            ListViewItem item = screenshots.Items[e.Item];
            string oldPath = (string)item.Tag;
            string fileName = e.Label;
            try
            {
                if (String.IsNullOrWhiteSpace(fileName) ||
                    fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    fileName.EndsWith(" ", StringComparison.Ordinal) ||
                    fileName.EndsWith(".", StringComparison.Ordinal) ||
                    !String.Equals(Path.GetExtension(fileName), ".png", StringComparison.OrdinalIgnoreCase) ||
                    String.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(fileName)))
                    throw new ArgumentException("Enter a valid file name and keep the .png extension.");

                string newPath = Path.Combine(saveDirectory, fileName);
                if (!String.Equals(oldPath, newPath, StringComparison.Ordinal))
                    File.Move(oldPath, newPath);
                item.Tag = newPath;
            }
            catch (Exception ex)
            {
                e.CancelEdit = true;
                MessageBox.Show("Could not rename the image:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DeleteSelectedScreenshot()
        {
            if (screenshots.SelectedItems.Count == 0)
                return;

            ListViewItem item = screenshots.SelectedItems[0];
            if (MessageBox.Show("Permanently delete image \"" + item.Text + "\"?", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            try
            {
                string path = (string)item.Tag;
                if (!File.Exists(path))
                    throw new FileNotFoundException("The image file does not exist or cannot be accessed.", path);
                File.Delete(path);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not delete the image:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            int imageIndex = item.ImageIndex;
            screenshots.Items.Remove(item);
            foreach (ListViewItem remaining in screenshots.Items)
            {
                if (remaining.ImageIndex > imageIndex)
                    remaining.ImageIndex--;
            }
            thumbnails.Images.RemoveAt(imageIndex);
            thumbnailImages[imageIndex].Dispose();
            thumbnailImages.RemoveAt(imageIndex);
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            status.Text = "Captures this session: " + screenshots.Items.Count + "\nSave location: " + saveDirectory;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                captureTimer.Dispose();
                thumbnails.Dispose();
                headingFont.Dispose();
                sectionFont.Dispose();
                foreach (Image image in thumbnailImages)
                    image.Dispose();
            }
            base.Dispose(disposing);
            if (disposing && appIcon != null)
                appIcon.Dispose();
        }
    }

    internal sealed class SelectionForm : Form
    {
        private readonly Bitmap screen;
        private Point start;
        private Point current;
        private bool selecting;
        private bool dragged;

        public Rectangle Selection { get; private set; }
        public bool IsClick { get; private set; }
        public Point ClickPosition { get; private set; }

        public SelectionForm(Bitmap screen, Rectangle desktop)
        {
            this.screen = screen;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = desktop;
            TopMost = true;
            ShowInTaskbar = false;
            Cursor = Cursors.Cross;
            KeyPreview = true;
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.DrawImageUnscaled(screen, Point.Empty);
            using (Brush shade = new SolidBrush(Color.FromArgb(100, Color.Black)))
                e.Graphics.FillRectangle(shade, ClientRectangle);

            if (selecting)
            {
                Rectangle rect = GetSelection();
                if (rect.Width > 0 && rect.Height > 0)
                {
                    e.Graphics.DrawImage(screen, rect, rect, GraphicsUnit.Pixel);
                    using (Pen border = new Pen(Color.DeepSkyBlue, 2))
                        e.Graphics.DrawRectangle(border, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
                }
            }
            const string instruction = "Drag to select a region; click an Xshell terminal line for a long capture; hold Esc to cancel";
            using (Brush background = new SolidBrush(Color.FromArgb(190, Color.Black)))
            using (Brush foreground = new SolidBrush(Color.White))
            {
                SizeF size = e.Graphics.MeasureString(instruction, Font);
                e.Graphics.FillRectangle(background, 10, 10, size.Width + 16, size.Height + 12);
                e.Graphics.DrawString(instruction, Font, foreground, 18, 16);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;
            start = Clamp(e.Location);
            current = start;
            selecting = true;
            dragged = false;
            Capture = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!selecting)
                return;
            current = Clamp(e.Location);
            UpdateDragged();
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!selecting || e.Button != MouseButtons.Left)
                return;
            current = Clamp(e.Location);
            UpdateDragged();
            Selection = GetSelection();
            selecting = false;
            Capture = false;
            if (!dragged)
            {
                IsClick = true;
                ClickPosition = PointToScreen(start);
                DialogResult = DialogResult.OK;
            }
            else if (Selection.Width > 0 && Selection.Height > 0)
                DialogResult = DialogResult.OK;
            else
                Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                DialogResult = DialogResult.Cancel;
            }
        }

        private Point Clamp(Point point)
        {
            return new Point(
                Math.Max(0, Math.Min(ClientSize.Width, point.X)),
                Math.Max(0, Math.Min(ClientSize.Height, point.Y)));
        }

        private void UpdateDragged()
        {
            Size tolerance = SystemInformation.DragSize;
            if (CaptureGesture.IsDrag(start.X, start.Y, current.X, current.Y, tolerance.Width, tolerance.Height))
                dragged = true;
        }

        private Rectangle GetSelection()
        {
            return Rectangle.FromLTRB(
                Math.Min(start.X, current.X), Math.Min(start.Y, current.Y),
                Math.Max(start.X, current.X), Math.Max(start.Y, current.Y));
        }
    }
}
