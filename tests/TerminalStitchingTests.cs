using System;
using SundialityCapture;

internal static class TerminalStitchingTests
{
    private sealed class FakeTerminal : ITerminalFrameSource
    {
        private readonly byte[] content;
        private readonly int contentHeight;
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int StartRow { get; private set; }
        public double Position;
        public int Moves;
        public bool CancelAfterMove;
        public bool ChangeBufferAfterMove;
        public bool FailRestore;
        public bool FailMove;
        public bool ChangeDuringFirstFrame;
        public bool IncorrectMovement;
        private readonly double originalPosition;

        public FakeTerminal(int width, int height, int contentHeight, int startRow, double position, bool repeated)
        {
            Width = width;
            Height = height;
            StartRow = startRow;
            Position = originalPosition = position;
            this.contentHeight = contentHeight;
            content = new byte[width * contentHeight * 4];
            for (int y = 0; y < contentHeight; y++)
                for (int x = 0; x < width; x++)
                {
                    int offset = (y * width + x) * 4;
                    int value = repeated ? 0 : (y * 41 + x * 17 + (y * y * 7)) % 251;
                    content[offset] = (byte)value;
                    content[offset + 1] = (byte)(repeated ? 0 : (y * 13 + x * 31) % 251);
                    content[offset + 2] = (byte)(repeated ? 0 : (y * 53 + x * 11) % 251);
                    content[offset + 3] = 255;
                }
        }

        public TerminalScrollState GetScrollState()
        {
            return new TerminalScrollState {
                Scrollable = contentHeight > Height,
                Position = Position,
                ViewSize = 100.0 * Height / contentHeight + (ChangeBufferAfterMove && Moves > 0 ? 1 : 0)
            };
        }

        public void SetScrollPosition(double position)
        {
            if (Moves > 0 && position == originalPosition && FailRestore)
                throw new InvalidOperationException("Simulated restore failure");
            if (position != originalPosition)
            {
                Moves++;
                Position = position;
                if (FailMove)
                    throw new InvalidOperationException("Simulated scroll failure");
            }
            Position = position;
        }

        public void Check()
        {
            if (CancelAfterMove && Moves > 0)
                throw new OperationCanceledException("Simulated cancellation");
        }

        public byte[] CaptureFrame()
        {
            int row = (int)Math.Round((contentHeight - Height) * Position / 100.0);
            if (IncorrectMovement && Moves > 0)
                row = Math.Min(contentHeight - Height, row + 12);
            byte[] frame = new byte[Width * Height * 4];
            Buffer.BlockCopy(content, row * Width * 4, frame, 0, frame.Length);
            if (ChangeDuringFirstFrame)
            {
                Position += 1;
                ChangeDuringFirstFrame = false;
            }
            return frame;
        }

        public byte[] Expected()
        {
            int row = (int)Math.Round((contentHeight - Height) * originalPosition / 100.0) + StartRow;
            byte[] expected = new byte[Width * (contentHeight - row) * 4];
            Buffer.BlockCopy(content, row * Width * 4, expected, 0, expected.Length);
            return expected;
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private static void ExpectFailure(FakeTerminal terminal, string expectedMessage)
    {
        try
        {
            TerminalStitching.Capture(terminal);
            throw new Exception("Expected capture to fail: " + expectedMessage);
        }
        catch (InvalidOperationException ex)
        {
            Assert(ex.Message.Contains(expectedMessage), "Unexpected error: " + ex.Message);
        }
    }

    private static void Main()
    {
        Assert(!CaptureGesture.IsDrag(100, 100, 102, 99, 6, 6), "Small pointer movement should be a click");
        Assert(CaptureGesture.IsDrag(100, 100, 104, 100, 6, 6), "Pointer movement should be a drag");

        FakeTerminal terminal = new FakeTerminal(64, 128, 400, 18, 17, false);
        StitchedFrame frame = TerminalStitching.Capture(terminal);
        byte[] expected = terminal.Expected();
        Assert(frame.Width == 64 && frame.Height * frame.Width * 4 == expected.Length, "Wrong output dimensions");
        Assert(Convert.ToBase64String(frame.Pixels) == Convert.ToBase64String(expected), "Wrong stitched pixels");
        Assert(terminal.Moves > 1 && terminal.Position == 17, "Scroll position not restored");

        FakeTerminal atBottom = new FakeTerminal(64, 128, 400, 18, 100, false);
        StitchedFrame bottom = TerminalStitching.Capture(atBottom);
        Assert(Convert.ToBase64String(bottom.Pixels) == Convert.ToBase64String(atBottom.Expected()), "Bottom capture incorrect");
        Assert(atBottom.Moves == 0, "Scrolled despite already being at bottom");

        FakeTerminal oneScreen = new FakeTerminal(64, 128, 128, 18, 0, false);
        Assert(Convert.ToBase64String(TerminalStitching.Capture(oneScreen).Pixels) ==
            Convert.ToBase64String(oneScreen.Expected()), "Single-screen capture incorrect");

        FakeTerminal repeated = new FakeTerminal(64, 128, 400, 18, 17, true);
        ExpectFailure(repeated, "Could not uniquely determine");
        Assert(repeated.Position == 17, "Ambiguous capture did not restore position");

        FakeTerminal cancelled = new FakeTerminal(64, 128, 400, 18, 17, false);
        cancelled.CancelAfterMove = true;
        try
        {
            TerminalStitching.Capture(cancelled);
            throw new Exception("Expected cancellation");
        }
        catch (OperationCanceledException)
        {
        }
        Assert(cancelled.Position == 17, "Cancelled capture did not restore position");

        FakeTerminal failedMove = new FakeTerminal(64, 128, 400, 18, 17, false);
        failedMove.FailMove = true;
        ExpectFailure(failedMove, "Simulated scroll failure");
        Assert(failedMove.Position == 17, "Failed scroll did not restore position");

        FakeTerminal wrongMovement = new FakeTerminal(64, 128, 400, 18, 17, false);
        wrongMovement.IncorrectMovement = true;
        ExpectFailure(wrongMovement, "does not match the scroll distance");
        Assert(wrongMovement.Position == 17, "Incorrect movement did not restore position");

        FakeTerminal changed = new FakeTerminal(64, 128, 400, 18, 17, false);
        changed.ChangeBufferAfterMove = true;
        ExpectFailure(changed, "buffer changed unexpectedly");
        Assert(changed.Position == 17, "Changed buffer did not restore position");

        FakeTerminal firstFrameChanged = new FakeTerminal(64, 128, 400, 18, 17, false);
        firstFrameChanged.ChangeDuringFirstFrame = true;
        ExpectFailure(firstFrameChanged, "scroll position or buffer changed during capture");
        Assert(firstFrameChanged.Moves == 0, "Scrolled after the initial frame changed");

        FakeTerminal invalidPosition = new FakeTerminal(64, 128, 400, 18, double.NaN, false);
        ExpectFailure(invalidPosition, "Could not determine the terminal scroll position");

        FakeTerminal pixels = new FakeTerminal(64, 128, 400, 18, 0, false);
        byte[] before = pixels.CaptureFrame();
        pixels.SetScrollPosition(20);
        byte[] after = pixels.CaptureFrame();
        after[(1 * 64 + 3) * 4] ^= 1;
        Assert(TerminalStitching.FindOverlap(before, after, 64, 128) == 0,
            "An overlap with an unsampled changed pixel must be rejected");
        byte[] changedPixel = (byte[])before.Clone();
        changedPixel[(1 * 64 + 3) * 4] ^= 1;
        Assert(!TerminalStitching.IsStable(before, changedPixel, 64, 128),
            "A changed pixel must not be treated as a stable frame");

        FakeTerminal restoreFailure = new FakeTerminal(64, 128, 400, 18, 17, true);
        restoreFailure.FailRestore = true;
        ExpectFailure(restoreFailure, "Could not restore");

        Console.WriteLine("Terminal capture simulations passed.");
    }
}
