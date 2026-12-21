$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing
$source = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\WordReport.cs') -Raw -Encoding UTF8
$tests = @'
namespace SundialityCapture
{
    using System;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.IO;
    using System.IO.Compression;
    using System.Text;
    using System.Xml;

    public static class WordReportTests
    {
        private static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        private static byte[] Read(ZipArchive archive, string name)
        {
            ZipArchiveEntry entry = archive.GetEntry(name);
            Assert(entry != null, "Missing " + name);
            using (Stream stream = entry.Open())
            using (MemoryStream result = new MemoryStream())
            {
                stream.CopyTo(result);
                return result.ToArray();
            }
        }

        public static void Run()
        {
            string directory = Path.Combine(Path.GetTempPath(), "SundialityWordTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string first = Path.Combine(directory, "first.png");
                string second = Path.Combine(directory, "second.png");
                using (Bitmap image = new Bitmap(4, 3))
                {
                    image.SetPixel(0, 0, Color.Red);
                    image.Save(first, ImageFormat.Png);
                    image.SetPixel(0, 0, Color.Blue);
                    image.Save(second, ImageFormat.Png);
                }
                string output = Path.Combine(directory, "report.docx");
                WordReport.Save("Test & <report>\nSecond line", new string[] { first, second }, output);
                using (FileStream stream = File.OpenRead(output))
                using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    byte[] xml = Read(archive, "word/document.xml");
                    XmlDocument document = new XmlDocument();
                    using (MemoryStream content = new MemoryStream(xml))
                        document.Load(content);
                    Assert(document.InnerText.Contains("Test & <report>") && document.InnerText.Contains("Second line"),
                        "Report text was not exported.");
                    string xmlText = Encoding.UTF8.GetString(xml);
                    Assert(xmlText.Contains("rId1") && xmlText.Contains("rId2"), "Image references are missing.");
                    Assert(Convert.ToBase64String(Read(archive, "word/media/image1.png")) ==
                        Convert.ToBase64String(File.ReadAllBytes(first)), "First image differs.");
                    Assert(Convert.ToBase64String(Read(archive, "word/media/image2.png")) ==
                        Convert.ToBase64String(File.ReadAllBytes(second)), "Second image differs.");
                    XmlDocument rels = new XmlDocument();
                    using (MemoryStream content = new MemoryStream(Read(archive, "word/_rels/document.xml.rels")))
                        rels.Load(content);
                }
                WordReport.Save("Replacement", new string[0], output);
                byte[] original = File.ReadAllBytes(output);
                bool rejected = false;
                try { WordReport.Save("invalid\0text", new string[] { first }, output); }
                catch (XmlException) { rejected = true; }
                Assert(rejected, "Invalid XML text was accepted.");
                Assert(Convert.ToBase64String(original) == Convert.ToBase64String(File.ReadAllBytes(output)),
                    "Failed export overwrote the document.");
                Assert(Directory.GetFiles(directory, ".*.tmp").Length == 0, "Temporary report remains.");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
'@
Add-Type -TypeDefinition ($source + "`n" + $tests) -ReferencedAssemblies System.Drawing, System.Security, System.IO.Compression, System.Xml
[SundialityCapture.WordReportTests]::Run()
Write-Output 'Word report tests passed.'
