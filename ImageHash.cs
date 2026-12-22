namespace SundialityCapture
{
    using System;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.IO;

    internal sealed class ImageHashMatch
    {
        public int Candidate;
        public int Distance;
        public bool Tied;
    }

    internal static class ImageHash
    {
        public static ImageHashMatch[] Match(byte[][] originals, byte[][] candidates)
        {
            if (candidates.Length == 0) throw new InvalidOperationException("Select at least one screenshot.");
            ulong[] hashes = new ulong[candidates.Length];
            for (int i = 0; i < candidates.Length; i++) hashes[i] = Compute(candidates[i]);
            ImageHashMatch[] results = new ImageHashMatch[originals.Length];
            for (int i = 0; i < originals.Length; i++)
            {
                ulong original = Compute(originals[i]);
                ImageHashMatch best = new ImageHashMatch { Candidate = -1, Distance = 65 };
                for (int j = 0; j < hashes.Length; j++)
                {
                    int distance = Distance(original, hashes[j]);
                    if (distance < best.Distance)
                    {
                        best.Candidate = j;
                        best.Distance = distance;
                        best.Tied = false;
                    }
                    else if (distance == best.Distance) best.Tied = true;
                }
                results[i] = best;
            }
            return results;
        }

        private static ulong Compute(byte[] data)
        {
            using (MemoryStream input = new MemoryStream(data))
            using (Image image = Image.FromStream(input))
            using (Bitmap bitmap = new Bitmap(9, 8))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.White);
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(image, 0, 0, 9, 8);
                ulong hash = 0;
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        Color left = bitmap.GetPixel(x, y);
                        Color right = bitmap.GetPixel(x + 1, y);
                        int a = 299 * left.R + 587 * left.G + 114 * left.B;
                        int b = 299 * right.R + 587 * right.G + 114 * right.B;
                        hash = (hash << 1) | (a > b ? 1UL : 0UL);
                    }
                return hash;
            }
        }

        private static int Distance(ulong a, ulong b)
        {
            ulong difference = a ^ b;
            int count = 0;
            while (difference != 0)
            {
                difference &= difference - 1;
                count++;
            }
            return count;
        }
    }
}
