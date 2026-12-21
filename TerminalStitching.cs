namespace SundialityCapture
{
    internal static class CaptureGesture
    {
        public static bool IsDrag(int startX, int startY, int x, int y, int width, int height)
        {
            return System.Math.Abs(x - startX) > width / 2 || System.Math.Abs(y - startY) > height / 2;
        }
    }

    internal struct TerminalScrollState
    {
        public bool Scrollable;
        public double Position;
        public double ViewSize;
    }

    internal interface ITerminalFrameSource
    {
        int Width { get; }
        int Height { get; }
        int StartRow { get; }
        TerminalScrollState GetScrollState();
        void SetScrollPosition(double position);
        void Check();
        byte[] CaptureFrame();
    }

    internal sealed class StitchedFrame
    {
        public int Width;
        public int Height;
        public byte[] Pixels;
    }

    internal static class TerminalStitching
    {
        private const int MaxHeight = 24000;
        private const long MaxPixels = 16000000;

        public static StitchedFrame Capture(ITerminalFrameSource source)
        {
            if (source.Width < 32 || source.Height < 32 ||
                source.StartRow < 0 || source.StartRow >= source.Height ||
                (long)source.Width * source.Height > MaxPixels)
                throw new System.InvalidOperationException("The terminal capture area is invalid or too large.");
            TerminalScrollState initial = source.GetScrollState();
            if (initial.Scrollable && !ValidScrollableState(initial))
                throw new System.InvalidOperationException("Could not determine the terminal scroll position.");

            bool moved = false;
            System.Exception failure = null;
            StitchedFrame result = null;
            try
            {
                System.Collections.Generic.List<byte[]> pieces = new System.Collections.Generic.List<byte[]>();
                int height = source.Height - source.StartRow;
                byte[] previous = source.CaptureFrame();
                Validate(previous, previous, source.Width, source.Height);
                TerminalScrollState firstState = source.GetScrollState();
                if (firstState.Scrollable != initial.Scrollable ||
                    (initial.Scrollable && (!ValidScrollableState(firstState) ||
                    System.Math.Abs(firstState.Position - initial.Position) > 0.001 ||
                    System.Math.Abs(firstState.ViewSize - initial.ViewSize) > 0.01)))
                    throw new System.InvalidOperationException("The scroll position or buffer changed during capture.");
                pieces.Add(Slice(previous, source.Width, source.StartRow, height));
                TerminalScrollState state = initial;
                for (int count = 0; state.Scrollable && state.Position < 99.999999; count++)
                {
                    source.Check();
                    if (count >= 500)
                        throw new System.InvalidOperationException("The scroll limit was exceeded, and no capture was saved.");
                    double step = state.ViewSize * 40.0 / (100.0 - state.ViewSize);
                    double next = System.Math.Min(100.0, state.Position + step);
                    if (next <= state.Position)
                        throw new System.InvalidOperationException("Could not calculate the terminal scroll distance.");
                    moved = true;
                    source.SetScrollPosition(next);
                    TerminalScrollState after = source.GetScrollState();
                    if (!after.Scrollable || !ValidScrollableState(after) || after.Position <= state.Position ||
                        System.Math.Abs(after.ViewSize - state.ViewSize) > 0.01)
                        throw new System.InvalidOperationException("The scroll position or buffer changed unexpectedly, so stitching cannot be performed safely.");
                    byte[] current = source.CaptureFrame();
                    TerminalScrollState captured = source.GetScrollState();
                    if (!captured.Scrollable || !ValidScrollableState(captured) ||
                        System.Math.Abs(captured.Position - after.Position) > 0.001 ||
                        System.Math.Abs(captured.ViewSize - after.ViewSize) > 0.01)
                        throw new System.InvalidOperationException("The scroll position or buffer changed during capture.");
                    int overlap = FindOverlap(previous, current, source.Width, source.Height);
                    if (overlap == 0)
                        throw new System.InvalidOperationException("Could not uniquely determine the capture overlap. Content may be duplicated or the screen may have changed.");
                    int addition = source.Height - overlap;
                    double expectedShift = source.Height * (captured.Position - state.Position) *
                        (100.0 - state.ViewSize) / (100.0 * state.ViewSize);
                    if (System.Math.Abs(addition - expectedShift) > System.Math.Max(4.0, source.Height * 0.05))
                        throw new System.InvalidOperationException("The image overlap does not match the scroll distance, so stitching cannot be performed safely.");
                    height += addition;
                    if (height > MaxHeight || (long)height * source.Width > MaxPixels)
                        throw new System.InvalidOperationException("The long capture exceeded the size limit, and no capture was saved.");
                    pieces.Add(Slice(current, source.Width, overlap, addition));
                    previous = current;
                    state = captured;
                }
                if (height > MaxHeight || (long)height * source.Width > MaxPixels)
                    throw new System.InvalidOperationException("The capture exceeded the size limit.");
                byte[] combined = new byte[height * source.Width * 4];
                int offset = 0;
                foreach (byte[] piece in pieces)
                {
                    System.Buffer.BlockCopy(piece, 0, combined, offset, piece.Length);
                    offset += piece.Length;
                }
                result = new StitchedFrame { Width = source.Width, Height = height, Pixels = combined };
            }
            catch (System.Exception ex)
            {
                failure = ex;
            }
            finally
            {
                if (moved)
                {
                    try
                    {
                        source.SetScrollPosition(initial.Position);
                        TerminalScrollState restored = source.GetScrollState();
                        if (!restored.Scrollable || !ValidScrollableState(restored) ||
                            System.Math.Abs(restored.Position - initial.Position) > 0.1)
                            throw new System.InvalidOperationException("The restored scroll position does not match the original position.");
                    }
                    catch (System.Exception ex)
                    {
                        result = null;
                        failure = new System.InvalidOperationException("Could not restore Xshell's original scroll position: " + ex.Message +
                            (failure == null ? "" : "\nCapture error: " + failure.Message), ex);
                    }
                }
            }
            if (failure != null)
            {
                if (failure is System.OperationCanceledException)
                    throw new System.OperationCanceledException(failure.Message, failure);
                throw new System.InvalidOperationException(failure.Message, failure);
            }
            return result;
        }

        private static bool ValidScrollableState(TerminalScrollState state)
        {
            return !System.Double.IsNaN(state.Position) && !System.Double.IsInfinity(state.Position) &&
                !System.Double.IsNaN(state.ViewSize) && !System.Double.IsInfinity(state.ViewSize) &&
                state.Position >= 0 && state.Position <= 100 && state.ViewSize > 0 && state.ViewSize < 100;
        }

        private static byte[] Slice(byte[] pixels, int width, int row, int height)
        {
            byte[] result = new byte[width * height * 4];
            System.Buffer.BlockCopy(pixels, row * width * 4, result, 0, result.Length);
            return result;
        }

        private static bool PixelDiffers(byte[] first, int firstOffset, byte[] second, int secondOffset)
        {
            return System.Math.Abs(first[firstOffset] - second[secondOffset]) +
                System.Math.Abs(first[firstOffset + 1] - second[secondOffset + 1]) +
                System.Math.Abs(first[firstOffset + 2] - second[secondOffset + 2]) > 24;
        }

        private static void Validate(byte[] first, byte[] second, int width, int height)
        {
            if (width < 32 || height < 32 || first == null || second == null ||
                (long)width * height * 4 != first.Length || first.Length != second.Length)
                throw new System.ArgumentException("Invalid terminal capture data.");
        }

        public static bool IsStable(byte[] first, byte[] second, int width, int height)
        {
            Validate(first, second, width, height);
            for (int offset = 0; offset < first.Length; offset += 4)
            {
                if (first[offset] != second[offset] || first[offset + 1] != second[offset + 1] ||
                    first[offset + 2] != second[offset + 2])
                    return false;
            }
            return true;
        }

        public static int FindOverlap(byte[] previous, byte[] current, int width, int height)
        {
            Validate(previous, current, width, height);
            int match = 0;
            int minimumOverlap = System.Math.Max(32, height / 4);
            for (int shift = 1; shift <= height - minimumOverlap; shift++)
            {
                int overlap = height - shift;
                int samples = ((overlap + 3) / 4) * ((width + 7) / 8);
                int allowed = samples / 200;
                int different = 0;
                for (int y = 0; y < overlap && different <= allowed; y += 4)
                {
                    for (int x = 0; x < width; x += 8)
                    {
                        int before = ((y + shift) * width + x) * 4;
                        int after = (y * width + x) * 4;
                        if (PixelDiffers(previous, before, current, after) && ++different > allowed)
                            break;
                    }
                }
                if (different <= allowed && ExactOverlap(previous, current, width, overlap, shift))
                {
                    if (match != 0)
                        return 0;
                    match = overlap;
                }
            }
            return match;
        }

        private static bool ExactOverlap(byte[] previous, byte[] current, int width, int overlap, int shift)
        {
            int before = shift * width * 4;
            int length = overlap * width * 4;
            for (int after = 0; after < length; after += 4, before += 4)
            {
                if (previous[before] != current[after] || previous[before + 1] != current[after + 1] ||
                    previous[before + 2] != current[after + 2])
                    return false;
            }
            return true;
        }
    }
}
