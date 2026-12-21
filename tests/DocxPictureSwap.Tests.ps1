$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing
$report = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\WordReport.cs') -Raw -Encoding UTF8
$swap = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\DocxPictureSwap.cs') -Raw -Encoding UTF8
$tests = @'
namespace SundialityCapture
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.IO;
    using System.IO.Compression;
    using System.Xml;

    public static class DocxPictureSwapTests
    {
        private static void Assert(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }

        private static byte[] Read(ZipArchive zip, string name)
        {
            using (Stream input = zip.GetEntry(name).Open())
            using (MemoryStream output = new MemoryStream())
            {
                input.CopyTo(output);
                return output.ToArray();
            }
        }

        public static void Run()
        {
            string dir = Path.Combine(Path.GetTempPath(), "SundialitySwapTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string first = Path.Combine(dir, "first.png");
                string second = Path.Combine(dir, "second.png");
                using (Bitmap image = new Bitmap(4, 3))
                {
                    image.SetPixel(0, 0, Color.Red);
                    image.Save(first, ImageFormat.Png);
                    image.SetPixel(0, 0, Color.Blue);
                    image.Save(second, ImageFormat.Png);
                }
                string template = Path.Combine(dir, "template.docx");
                WordReport.Save("Template text", new string[] { first, second }, template);
                using (FileStream file = File.Open(template, FileMode.Open))
                using (ZipArchive zip = new ZipArchive(file, ZipArchiveMode.Update))
                {
                    ZipArchiveEntry entry = zip.GetEntry("word/document.xml");
                    XmlDocument xml = new XmlDocument();
                    using (Stream stream = entry.Open()) xml.Load(stream);
                    XmlNamespaceManager ns = new XmlNamespaceManager(xml.NameTable);
                    ns.AddNamespace("a", "http://schemas.openxmlformats.org/drawingml/2006/main");
                    string office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
                    XmlNodeList images = xml.SelectNodes("//a:blip", ns);
                    ((XmlElement)images[1]).SetAttribute("embed", office, ((XmlElement)images[0]).GetAttribute("embed", office));
                    entry.Delete();
                    using (Stream stream = zip.CreateEntry("word/document.xml").Open()) xml.Save(stream);
                }
                byte[] original = File.ReadAllBytes(template);
                DocxPictureSwap engine = DocxPictureSwap.Load(template);
                Assert(engine.Pictures.Count == 2, "Expected two picture instances.");
                string output = Path.Combine(dir, "output.docx");
                engine.Save(output, new Dictionary<int, byte[]> { { 0, File.ReadAllBytes(second) } });
                Assert(Convert.ToBase64String(original) == Convert.ToBase64String(File.ReadAllBytes(template)),
                    "The template was modified.");
                DocxPictureSwap result = DocxPictureSwap.Load(output);
                Assert(Convert.ToBase64String(result.Pictures[0].Data) == Convert.ToBase64String(File.ReadAllBytes(second)),
                    "Replacement image differs.");
                Assert(Convert.ToBase64String(result.Pictures[1].Data) == Convert.ToBase64String(File.ReadAllBytes(first)),
                    "Shared unselected image changed.");
                using (FileStream file = File.OpenRead(output))
                using (ZipArchive zip = new ZipArchive(file, ZipArchiveMode.Read))
                {
                    XmlDocument xml = new XmlDocument();
                    using (MemoryStream content = new MemoryStream(Read(zip, "word/document.xml"))) xml.Load(content);
                    Assert(xml.InnerText.Contains("Template text"), "Template text was not retained.");
                }
                byte[] before = File.ReadAllBytes(output);
                bool rejected = false;
                try { engine.Save(output, new Dictionary<int, byte[]> { { 0, new byte[] { 1, 2 } } }); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "Invalid image was accepted.");
                Assert(Convert.ToBase64String(before) == Convert.ToBase64String(File.ReadAllBytes(output)),
                    "Failed replacement overwrote output.");
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
'@
Add-Type -TypeDefinition ($report + "`n" + $swap + "`n" + $tests) -ReferencedAssemblies System.Drawing, System.Security, System.IO.Compression, System.Xml, System.Core
[SundialityCapture.DocxPictureSwapTests]::Run()
Write-Output 'Word template picture replacement tests passed.'
