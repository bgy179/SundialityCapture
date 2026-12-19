namespace SundialityCapture
{
    using System;
    using System.Diagnostics;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.Runtime.InteropServices;
    using System.Threading;
    using System.Windows.Automation;
    using System.Windows.Automation.Text;
    using System.Windows.Forms;

    internal static class TerminalCapture
    {
        private static readonly IntPtr TopMost = new IntPtr(-1);
        private static readonly IntPtr NotTopMost = new IntPtr(-2);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(NativePoint point);
        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        private static extern IntPtr GetWindowLong64(IntPtr window, int index);
        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect rectangle);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

        public static Bitmap Capture(Point clicked)
        {
            Thread.Sleep(150);
            NativePoint point = new NativePoint { X = clicked.X, Y = clicked.Y };
            IntPtr target = GetAncestor(WindowFromPoint(point), 2);
            uint processId;
            if (target == IntPtr.Zero || GetWindowThreadProcessId(target, out processId) == 0)
                throw new InvalidOperationException("无法找到点击位置的窗口。");
            using (Process process = Process.GetProcessById((int)processId))
            {
                if (!String.Equals(process.ProcessName, "Xshell", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("单击位置不是 Xshell 窗口，请重新选择或拖动截取区域。");
            }

            int extendedStyle = IntPtr.Size == 8 ? (int)GetWindowLong64(target, -20).ToInt64() : GetWindowLong32(target, -20);
            bool wasTopMost = (extendedStyle & 8) != 0;
            bool changedTopMost = false;
            Exception failure = null;
            Bitmap result = null;
            try
            {
                if (!wasTopMost)
                {
                    if (!SetWindowPos(target, TopMost, 0, 0, 0, 0, 0x0003))
                        throw new InvalidOperationException("无法将 Xshell 窗口置顶。");
                    changedTopMost = true;
                }
                if (!SetForegroundWindow(target) || GetAncestor(GetForegroundWindow(), 2) != target)
                    throw new InvalidOperationException("无法激活 Xshell 窗口。");
                Thread.Sleep(200);
                result = CaptureActive(target, clicked);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                if (changedTopMost && IsWindow(target) && !SetWindowPos(target, NotTopMost, 0, 0, 0, 0, 0x0003))
                {
                    if (result != null)
                    {
                        result.Dispose();
                        result = null;
                    }
                    failure = new InvalidOperationException("无法恢复 Xshell 原来的置顶状态。" +
                        (failure == null ? "" : "\n截图错误：" + failure.Message), failure);
                }
            }
            if (failure != null)
            {
                if (failure is OperationCanceledException)
                    throw new OperationCanceledException(failure.Message, failure);
                throw new InvalidOperationException(failure.Message, failure);
            }
            return result;
        }

        private static Bitmap CaptureActive(IntPtr target, Point clicked)
        {
            AutomationElement element = AutomationElement.FromPoint(new System.Windows.Point(clicked.X, clicked.Y));
            TextPattern text = null;
            AutomationElement textElement = null;
            for (AutomationElement current = element; current != null; current = TreeWalker.RawViewWalker.GetParent(current))
            {
                object pattern;
                if (current.TryGetCurrentPattern(TextPattern.Pattern, out pattern))
                {
                    text = (TextPattern)pattern;
                    textElement = current;
                    break;
                }
                if (current.Current.NativeWindowHandle == target.ToInt64())
                    break;
            }
            if (text == null || textElement.Current.ControlType == ControlType.Edit)
                throw new InvalidOperationException("无法识别点击位置的终端文本；该 Xshell 版本或控件可能不提供所需的辅助功能接口。");

            System.Windows.Rect bounds = textElement.Current.BoundingRectangle;
            Rectangle area = Rectangle.FromLTRB((int)Math.Ceiling(bounds.Left), (int)Math.Ceiling(bounds.Top),
                (int)Math.Floor(bounds.Right), (int)Math.Floor(bounds.Bottom));
            if (!area.Contains(clicked) || area.Width < 32 || area.Height < 32)
                throw new InvalidOperationException("无法确定终端内容区。");
            bool onOneScreen = false;
            foreach (Screen screen in Screen.AllScreens)
                if (screen.Bounds.Contains(area))
                    onOneScreen = true;
            if (!onOneScreen)
                throw new InvalidOperationException("请将终端内容区完整移到同一个显示器上。");

            TextPatternRange line = text.RangeFromPoint(new System.Windows.Point(clicked.X, clicked.Y));
            line.ExpandToEnclosingUnit(TextUnit.Line);
            System.Windows.Rect[] lineRects = line.GetBoundingRectangles();
            int lineTop = -1;
            foreach (System.Windows.Rect lineRect in lineRects)
            {
                if (clicked.Y >= lineRect.Top && clicked.Y < lineRect.Bottom)
                {
                    lineTop = Math.Max(area.Top, (int)Math.Floor(lineRect.Top));
                    break;
                }
            }
            if (lineTop < area.Top || lineTop >= area.Bottom)
                throw new InvalidOperationException("无法确定点击位置所在的终端行，请点击一行可见文字。");

            object scrollObject;
            if (!textElement.TryGetCurrentPattern(ScrollPattern.Pattern, out scrollObject))
                throw new InvalidOperationException("终端没有提供可验证的滚动接口，无法安全地截取长图。");
            ScrollPattern scroll = (ScrollPattern)scrollObject;
            StitchedFrame frame = TerminalStitching.Capture(
                new WindowFrameSource(target, textElement, area, lineTop - area.Top, scroll));
            Bitmap result = new Bitmap(frame.Width, frame.Height, PixelFormat.Format32bppArgb);
            try
            {
                BitmapData data = result.LockBits(new Rectangle(0, 0, frame.Width, frame.Height),
                    ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    for (int y = 0; y < frame.Height; y++)
                        Marshal.Copy(frame.Pixels, y * frame.Width * 4, IntPtr.Add(data.Scan0, y * data.Stride), frame.Width * 4);
                }
                finally
                {
                    result.UnlockBits(data);
                }
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        private sealed class WindowFrameSource : ITerminalFrameSource
        {
            private readonly IntPtr target;
            private readonly AutomationElement element;
            private readonly Rectangle area;
            private readonly ScrollPattern scroll;
            public int Width { get { return area.Width; } }
            public int Height { get { return area.Height; } }
            public int StartRow { get; private set; }

            public WindowFrameSource(IntPtr target, AutomationElement element, Rectangle area, int startRow, ScrollPattern scroll)
            {
                this.target = target;
                this.element = element;
                this.area = area;
                this.scroll = scroll;
                StartRow = startRow;
            }

            public TerminalScrollState GetScrollState()
            {
                ScrollPattern.ScrollPatternInformation value = scroll.Current;
                return new TerminalScrollState {
                    Scrollable = value.VerticallyScrollable,
                    Position = value.VerticalScrollPercent,
                    ViewSize = value.VerticalViewSize
                };
            }

            public void SetScrollPosition(double position)
            {
                scroll.SetScrollPercent(ScrollPattern.NoScroll, position);
                Thread.Sleep(200);
            }

            public void Check()
            {
                CheckWindow(target, element, area);
            }

            public byte[] CaptureFrame()
            {
                byte[] pixels;
                using (Bitmap frame = StableFrame(target, element, area, out pixels))
                    return pixels;
            }
        }

        private static Bitmap StableFrame(IntPtr target, AutomationElement element, Rectangle area, out byte[] pixels)
        {
            CheckWindow(target, element, area);
            using (Bitmap first = ScreenFrame(area))
            {
                byte[] before = Pixels(first);
                Thread.Sleep(180);
                CheckWindow(target, element, area);
                Bitmap second = ScreenFrame(area);
                try
                {
                    pixels = Pixels(second);
                    if (!TerminalStitching.IsStable(before, pixels, area.Width, area.Height))
                        throw new InvalidOperationException("终端画面正在变化，无法安全截图。");
                    return second;
                }
                catch
                {
                    second.Dispose();
                    throw;
                }
            }
        }

        private static Bitmap ScreenFrame(Rectangle area)
        {
            Bitmap bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
            try
            {
                using (Graphics graphics = Graphics.FromImage(bitmap))
                    graphics.CopyFromScreen(area.Location, Point.Empty, area.Size, CopyPixelOperation.SourceCopy);
                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }

        private static byte[] Pixels(Bitmap bitmap)
        {
            Rectangle rectangle = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            BitmapData data = bitmap.LockBits(rectangle, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                byte[] pixels = new byte[bitmap.Width * bitmap.Height * 4];
                for (int y = 0; y < bitmap.Height; y++)
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, y * bitmap.Width * 4, bitmap.Width * 4);
                return pixels;
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }

        private static void CheckCancelled()
        {
            if ((GetAsyncKeyState((int)Keys.Escape) & 0x8000) != 0)
                throw new OperationCanceledException("已取消终端长截图。");
        }

        private static void CheckWindow(IntPtr target, AutomationElement element, Rectangle area)
        {
            CheckCancelled();
            if (!IsWindow(target) || !IsWindowVisible(target) || GetAncestor(GetForegroundWindow(), 2) != target)
                throw new InvalidOperationException("Xshell 窗口已关闭、隐藏或失去焦点。");
            System.Windows.Rect current = element.Current.BoundingRectangle;
            Rectangle actual = Rectangle.FromLTRB((int)Math.Ceiling(current.Left), (int)Math.Ceiling(current.Top),
                (int)Math.Floor(current.Right), (int)Math.Floor(current.Bottom));
            if (actual != area)
                throw new InvalidOperationException("终端窗口的位置或大小已变化。");
            bool foundTarget = false;
            bool covered = false;
            bool checkFailed = false;
            EnumWindowsCallback callback = delegate(IntPtr window, IntPtr unused)
            {
                if (window == target)
                {
                    foundTarget = true;
                    return false;
                }
                NativeRect rect;
                if (!IsWindowVisible(window))
                    return true;
                int cloaked;
                if (DwmGetWindowAttribute(window, 14, out cloaked, sizeof(int)) != 0 ||
                    !GetWindowRect(window, out rect))
                {
                    checkFailed = true;
                    return false;
                }
                if (cloaked == 0 && Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom).IntersectsWith(area))
                {
                    covered = true;
                    return false;
                }
                return true;
            };
            EnumWindows(callback, IntPtr.Zero);
            GC.KeepAlive(callback);
            if (covered || checkFailed || !foundTarget)
                throw new InvalidOperationException("终端内容区被其他窗口遮挡，或无法确认窗口状态。");
        }
    }

    internal sealed class TerminalPreviewForm : Form
    {
        private readonly Bitmap image;
        private readonly PictureBox picture;
        private Point start;
        private bool dragging;
        public Rectangle Selection { get; private set; }

        public TerminalPreviewForm(Bitmap image)
        {
            this.image = image;
            Selection = new Rectangle(0, 0, image.Width, image.Height);
            Text = "终端长截图预览";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(900, 700);
            MinimumSize = new Size(450, 300);
            KeyPreview = true;

            FlowLayoutPanel toolbar = new FlowLayoutPanel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 45;
            Button save = new Button { Text = "保存", AutoSize = true };
            save.Click += delegate { DialogResult = DialogResult.OK; };
            Button reset = new Button { Text = "恢复完整图片", AutoSize = true };
            reset.Click += delegate
            {
                Selection = new Rectangle(0, 0, image.Width, image.Height);
                picture.Invalidate();
            };
            Button cancel = new Button { Text = "取消", AutoSize = true };
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            toolbar.Controls.Add(save);
            toolbar.Controls.Add(reset);
            toolbar.Controls.Add(cancel);
            toolbar.Controls.Add(new Label { Text = "拖动选择裁剪区域，未选择时保存完整图片", AutoSize = true, Padding = new Padding(6, 8, 0, 0) });

            Panel panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            picture = new PictureBox { Image = image, Size = image.Size, SizeMode = PictureBoxSizeMode.Normal };
            picture.MouseDown += PictureMouseDown;
            picture.MouseMove += PictureMouseMove;
            picture.MouseUp += PictureMouseUp;
            picture.Paint += PicturePaint;
            panel.Controls.Add(picture);
            Controls.Add(panel);
            Controls.Add(toolbar);
            CancelButton = cancel;
        }

        private void PictureMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
                return;
            start = Clamp(e.Location);
            dragging = true;
            picture.Capture = true;
        }

        private void PictureMouseMove(object sender, MouseEventArgs e)
        {
            if (!dragging)
                return;
            SetSelection(Clamp(e.Location));
        }

        private void PictureMouseUp(object sender, MouseEventArgs e)
        {
            if (!dragging || e.Button != MouseButtons.Left)
                return;
            dragging = false;
            picture.Capture = false;
            SetSelection(Clamp(e.Location));
            if (Selection.Width == 0 || Selection.Height == 0)
                Selection = new Rectangle(0, 0, image.Width, image.Height);
            picture.Invalidate();
        }

        private void PicturePaint(object sender, PaintEventArgs e)
        {
            if (Selection.Width > 0 && Selection.Height > 0 &&
                Selection != new Rectangle(0, 0, image.Width, image.Height))
            {
                using (Pen pen = new Pen(Color.DeepSkyBlue, 2))
                    e.Graphics.DrawRectangle(pen, Selection.X, Selection.Y, Selection.Width - 1, Selection.Height - 1);
            }
        }

        private Point Clamp(Point point)
        {
            return new Point(Math.Max(0, Math.Min(image.Width, point.X)), Math.Max(0, Math.Min(image.Height, point.Y)));
        }

        private void SetSelection(Point end)
        {
            Selection = Rectangle.FromLTRB(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
                Math.Max(start.X, end.X), Math.Max(start.Y, end.Y));
            picture.Invalidate();
        }
    }
}
