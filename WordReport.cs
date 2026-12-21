namespace SundialityCapture
{
    using System;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.Globalization;
    using System.IO;
    using System.IO.Compression;
    using System.Security;
    using System.Text;
    using System.Xml;

    internal static class WordReport
    {
        public static void Save(string text, string[] images, string destination)
        {
            if (String.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException("There is no report text to save.");
            string directory = Path.GetDirectoryName(Path.GetFullPath(destination));
            string temporary = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
            bool created = false;
            try
            {
                using (FileStream file = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    created = true;
                    using (ZipArchive archive = new ZipArchive(file, ZipArchiveMode.Create))
                        Create(archive, text, images);
                }
                if (File.Exists(destination))
                    File.Replace(temporary, destination, null);
                else
                    File.Move(temporary, destination);
            }
            finally
            {
                if (created && File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        private static void Create(ZipArchive archive, string text, string[] images)
        {
            WriteText(archive, "[Content_Types].xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                "<Default Extension=\"png\" ContentType=\"image/png\"/>" +
                "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
            WriteText(archive, "_rels/.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");

            StringBuilder body = new StringBuilder();
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            foreach (string line in normalized.Split('\n'))
            {
                XmlConvert.VerifyXmlChars(line);
                body.Append("<w:p><w:r><w:t xml:space=\"preserve\">");
                body.Append(SecurityElement.Escape(line));
                body.Append("</w:t></w:r></w:p>");
            }
            StringBuilder relationships = new StringBuilder();
            for (int i = 0; i < images.Length; i++)
            {
                byte[] data = File.ReadAllBytes(images[i]);
                int width;
                int height;
                using (MemoryStream input = new MemoryStream(data))
                using (Image image = Image.FromStream(input))
                {
                    if (image.RawFormat.Guid != ImageFormat.Png.Guid || image.Width <= 0 || image.Height <= 0)
                        throw new InvalidOperationException("Could not read PNG image: " + images[i]);
                    width = image.Width;
                    height = image.Height;
                }
                string number = (i + 1).ToString(CultureInfo.InvariantCulture);
                ZipArchiveEntry entry = archive.CreateEntry("word/media/image" + number + ".png");
                using (Stream stream = entry.Open())
                    stream.Write(data, 0, data.Length);
                double scale = Math.Min(1.0, Math.Min(6.5 * 914400.0 / (width * 9525.0),
                    8.5 * 914400.0 / (height * 9525.0)));
                string cx = Math.Max(1L, (long)Math.Round(width * 9525.0 * scale)).ToString(CultureInfo.InvariantCulture);
                string cy = Math.Max(1L, (long)Math.Round(height * 9525.0 * scale)).ToString(CultureInfo.InvariantCulture);
                body.Append("<w:p><w:r><w:t>Image " + number + "</w:t></w:r></w:p>");
                body.Append("<w:p><w:r><w:drawing><wp:inline><wp:extent cx=\"" + cx + "\" cy=\"" + cy +
                    "\"/><wp:docPr id=\"" + number + "\" name=\"Image " + number +
                    "\"/><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">" +
                    "<pic:pic><pic:nvPicPr><pic:cNvPr id=\"" + number + "\" name=\"image" + number +
                    ".png\"/><pic:cNvPicPr/></pic:nvPicPr><pic:blipFill><a:blip r:embed=\"rId" + number +
                    "\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill><pic:spPr><a:xfrm>" +
                    "<a:off x=\"0\" y=\"0\"/><a:ext cx=\"" + cx + "\" cy=\"" + cy +
                    "\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr>" +
                    "</pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>");
                relationships.Append("<Relationship Id=\"rId" + number +
                    "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/image" + number + ".png\"/>");
            }
            WriteText(archive, "word/document.xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" " +
                "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" " +
                "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" " +
                "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" " +
                "xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><w:body>" +
                body + "<w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/>" +
                "<w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" " +
                "w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>");
            WriteText(archive, "word/_rels/document.xml.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                relationships + "</Relationships>");
        }

        private static void WriteText(ZipArchive archive, string name, string text)
        {
            ZipArchiveEntry entry = archive.CreateEntry(name);
            using (Stream stream = entry.Open())
            using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(text);
        }
    }
}
