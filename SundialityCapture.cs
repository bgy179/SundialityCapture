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
        private bool captureFullScreen;

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);

        public MainForm()
        {
            string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (String.IsNullOrEmpty(pictures))
                throw new InvalidOperationException("无法找到系统的图片文件夹。");
            saveDirectory = Path.Combine(pictures, "SundialityCapture");

            Text = "Sundiality Capture";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(640, 450);
            Size = new Size(860, 600);

            FlowLayoutPanel toolbar = new FlowLayoutPanel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 50;
            toolbar.Padding = new Padding(8, 8, 0, 0);

            Button regionButton = new Button();
            regionButton.Text = "区域截图";
            regionButton.AutoSize = true;
            regionButton.Click += delegate { BeginCapture(false); };
            toolbar.Controls.Add(regionButton);

            Button fullButton = new Button();
            fullButton.Text = "全屏截图";
            fullButton.AutoSize = true;
            fullButton.Click += delegate { BeginCapture(true); };
            toolbar.Controls.Add(fullButton);

            Button folderButton = new Button();
            folderButton.Text = "打开保存文件夹";
            folderButton.AutoSize = true;
            folderButton.Click += delegate { OpenFolder(); };
            toolbar.Controls.Add(folderButton);

            Button renameButton = new Button();
            renameButton.Text = "重命名";
            renameButton.AutoSize = true;
            renameButton.Enabled = false;
            renameButton.Click += delegate
            {
                if (screenshots.SelectedItems.Count == 0)
                    return;
                screenshots.Focus();
                screenshots.SelectedItems[0].BeginEdit();
            };
            toolbar.Controls.Add(renameButton);

            Button deleteButton = new Button();
            deleteButton.Text = "删除";
            deleteButton.AutoSize = true;
            deleteButton.Enabled = false;
            deleteButton.Click += delegate { DeleteSelectedScreenshot(); };
            toolbar.Controls.Add(deleteButton);

            Label hint = new Label();
            hint.Text = "双击文件名重命名，双击图片打开；截图按 Esc 取消";
            hint.AutoSize = true;
            hint.Padding = new Padding(8, 6, 0, 0);
            toolbar.Controls.Add(hint);

            thumbnails = new ImageList();
            thumbnails.ImageSize = new Size(180, 110);
            thumbnails.ColorDepth = ColorDepth.Depth32Bit;

            screenshots = new ListView();
            screenshots.Dock = DockStyle.Fill;
            screenshots.View = View.LargeIcon;
            screenshots.LargeImageList = thumbnails;
            screenshots.MultiSelect = false;
            screenshots.LabelEdit = true;
            screenshots.SelectedIndexChanged += delegate
            {
                renameButton.Enabled = screenshots.SelectedItems.Count > 0;
                deleteButton.Enabled = screenshots.SelectedItems.Count > 0;
            };
            screenshots.AfterLabelEdit += RenameScreenshot;
            screenshots.MouseDoubleClick += ScreenshotMouseDoubleClick;

            status = new Label();
            status.Dock = DockStyle.Bottom;
            status.Height = 42;
            status.Padding = new Padding(10, 4, 10, 4);
            status.Text = "本次截图：0 张\n保存位置：" + saveDirectory;

            Controls.Add(screenshots);
            Controls.Add(status);
            Controls.Add(toolbar);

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
            Hide();
            captureTimer.Start();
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
                status.Text = "已取消终端长截图。\n保存位置：" + saveDirectory;
            }
            catch (Exception ex)
            {
                MessageBox.Show("截图或保存失败：\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Show();
                WindowState = FormWindowState.Normal;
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
                throw new InvalidOperationException("图片已保存至 " + path + "，但无法加入列表：" + ex.Message, ex);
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
                MessageBox.Show("无法打开保存文件夹：\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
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
                MessageBox.Show("无法打开图片：\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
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
                    throw new ArgumentException("请输入有效的文件名，并保留 .png 扩展名。");

                string newPath = Path.Combine(saveDirectory, fileName);
                if (!String.Equals(oldPath, newPath, StringComparison.Ordinal))
                    File.Move(oldPath, newPath);
                item.Tag = newPath;
            }
            catch (Exception ex)
            {
                e.CancelEdit = true;
                MessageBox.Show("无法重命名图片：\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DeleteSelectedScreenshot()
        {
            if (screenshots.SelectedItems.Count == 0)
                return;

            ListViewItem item = screenshots.SelectedItems[0];
            if (MessageBox.Show("确定要永久删除图片“" + item.Text + "”吗？", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            try
            {
                string path = (string)item.Tag;
                if (!File.Exists(path))
                    throw new FileNotFoundException("图片文件不存在或无法访问。", path);
                File.Delete(path);
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法删除图片：\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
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
            status.Text = "本次截图：" + screenshots.Items.Count + " 张\n保存位置：" + saveDirectory;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                captureTimer.Dispose();
                thumbnails.Dispose();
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
            const string instruction = "拖动选择区域；单击 Xshell 终端行截长图；按住 Esc 取消";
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
