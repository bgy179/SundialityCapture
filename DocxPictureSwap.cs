namespace SundialityCapture
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Xml;

    internal sealed class DocxPicture
    {
        public int Index;
        public string Part;
        public int PartIndex;
        public byte[] Data;
    }

    internal sealed class DocxPictureSwap
    {
        private const long MaxFile = 100L * 1024 * 1024;
        private const long MaxPart = 32L * 1024 * 1024;
        private const string Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
        private const string OfficeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
        private const string ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
        private const string Vml = "urn:schemas-microsoft-com:vml";
        private readonly byte[] template;
        public readonly List<DocxPicture> Pictures = new List<DocxPicture>();

        private DocxPictureSwap(byte[] template)
        {
            this.template = template;
        }

        public static DocxPictureSwap Load(string path)
        {
            if (!String.Equals(Path.GetExtension(path), ".docx", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Choose a .docx template for image replacement.");
            FileInfo file = new FileInfo(path);
            if (!file.Exists || file.Length == 0 || file.Length > MaxFile)
                throw new InvalidOperationException("The template must be between 1 byte and 100 MiB.");
            byte[] data = File.ReadAllBytes(path);
            if (data.Length == 0 || data.Length > MaxFile)
                throw new InvalidOperationException("The template must be between 1 byte and 100 MiB.");
            DocxPictureSwap result = new DocxPictureSwap(data);
            using (MemoryStream stream = new MemoryStream(data))
            using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                EnsureUniqueEntries(archive);
                Dictionary<string, byte[]> imageCache = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                long totalImages = 0;
                List<string> parts = new List<string> { "word/document.xml" };
                parts.AddRange(archive.Entries.Select(e => e.FullName)
                    .Where(n => Regex.IsMatch(n, @"^word/(header|footer)[0-9]+\.xml$", RegexOptions.CultureInvariant))
                    .OrderBy(n => n, StringComparer.Ordinal));
                foreach (string part in parts)
                {
                    XmlDocument xml = ReadXml(archive, part);
                    XmlNodeList nodes = FindImages(xml);
                    if (nodes.Count == 0)
                        continue;
                    XmlDocument rels = ReadXml(archive, RelationshipPath(part));
                    for (int i = 0; i < nodes.Count; i++)
                    {
                        XmlElement node = (XmlElement)nodes[i];
                        string relationshipId = RelationshipId(node);
                        XmlElement relation = FindRelationship(rels, relationshipId);
                        if (relation == null || relation.GetAttribute("TargetMode") == "External" ||
                            relation.GetAttribute("Type") != OfficeRel + "/image")
                            throw new InvalidOperationException("The template contains an unsupported image reference in " + part + ".");
                        string imagePath = ResolveTarget(part, relation.GetAttribute("Target"));
                        byte[] image;
                        if (!imageCache.TryGetValue(imagePath, out image))
                        {
                            image = ReadEntry(archive, imagePath, MaxPart);
                            totalImages += image.LongLength;
                            if (totalImages > MaxFile)
                                throw new InvalidOperationException("The template contains too much embedded image data.");
                            imageCache.Add(imagePath, image);
                        }
                        if (result.Pictures.Count >= 600)
                            throw new InvalidOperationException("The template contains more than 600 pictures.");
                        result.Pictures.Add(new DocxPicture {
                            Index = result.Pictures.Count, Part = part, PartIndex = i, Data = image
                        });
                    }
                }
            }
            if (result.Pictures.Count == 0)
                throw new InvalidOperationException("No embedded pictures were found in the template.");
            return result;
        }

        public void Save(string destination, IDictionary<int, byte[]> replacements)
        {
            if (replacements == null || replacements.Count == 0)
                throw new InvalidOperationException("Choose at least one image to replace.");
            foreach (KeyValuePair<int, byte[]> pair in replacements)
            {
                if (pair.Key < 0 || pair.Key >= Pictures.Count || !IsPng(pair.Value))
                    throw new InvalidOperationException("An image selection is invalid or is not a PNG image.");
            }
            string directory = Path.GetDirectoryName(Path.GetFullPath(destination));
            string temporary = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
            bool created = false;
            try
            {
                using (FileStream file = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    created = true;
                    file.Write(template, 0, template.Length);
                    file.Position = 0;
                    using (ZipArchive archive = new ZipArchive(file, ZipArchiveMode.Update))
                    {
                        XmlDocument types = ReadXml(archive, "[Content_Types].xml");
                        EnsurePngType(types);
                        foreach (IGrouping<string, DocxPicture> part in Pictures
                            .Where(p => replacements.ContainsKey(p.Index)).GroupBy(p => p.Part))
                        {
                            XmlDocument xml = ReadXml(archive, part.Key);
                            XmlDocument rels = ReadXml(archive, RelationshipPath(part.Key));
                            XmlNodeList nodes = FindImages(xml);
                            foreach (DocxPicture picture in part)
                            {
                                XmlElement node = (XmlElement)nodes[picture.PartIndex];
                                string id = "rId" + Guid.NewGuid().ToString("N");
                                string imageName = "sundiality-" + Guid.NewGuid().ToString("N") + ".png";
                                XmlElement relation = rels.CreateElement("Relationship", PackageRel);
                                relation.SetAttribute("Id", id);
                                relation.SetAttribute("Type", OfficeRel + "/image");
                                relation.SetAttribute("Target", "media/" + imageName);
                                rels.DocumentElement.AppendChild(relation);
                                node.SetAttribute(node.LocalName == "blip" ? "embed" : "id", OfficeRel, id);
                                ZipArchiveEntry entry = archive.CreateEntry("word/media/" + imageName);
                                using (Stream output = entry.Open())
                                {
                                    byte[] image = replacements[picture.Index];
                                    output.Write(image, 0, image.Length);
                                }
                            }
                            WriteXml(archive, part.Key, xml);
                            WriteXml(archive, RelationshipPath(part.Key), rels);
                        }
                        WriteXml(archive, "[Content_Types].xml", types);
                    }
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

        private static bool IsPng(byte[] data)
        {
            byte[] signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
            if (data == null || data.Length < signature.Length || data.Length > MaxPart)
                return false;
            for (int i = 0; i < signature.Length; i++)
                if (data[i] != signature[i]) return false;
            return true;
        }

        private static string RelationshipPath(string part)
        {
            return "word/_rels/" + part.Substring("word/".Length) + ".rels";
        }

        private static string ResolveTarget(string part, string target)
        {
            Uri root = new Uri("https://docx.invalid/" + part);
            Uri resolved;
            if (String.IsNullOrEmpty(target) || !Uri.TryCreate(root, target, out resolved) ||
                resolved.Scheme != "https" || resolved.Host != "docx.invalid" ||
                resolved.Query.Length != 0 || resolved.Fragment.Length != 0)
                throw new InvalidOperationException("The template contains an invalid image path.");
            return Uri.UnescapeDataString(resolved.AbsolutePath.TrimStart('/'));
        }

        private static XmlNodeList FindImages(XmlDocument xml)
        {
            XmlNamespaceManager ns = new XmlNamespaceManager(xml.NameTable);
            ns.AddNamespace("a", Drawing);
            ns.AddNamespace("v", Vml);
            ns.AddNamespace("r", OfficeRel);
            if (xml.SelectSingleNode("//a:blip[@r:link]", ns) != null)
                throw new InvalidOperationException("The template contains an unsupported linked image.");
            XmlNodeList nodes = xml.SelectNodes("//a:blip[@r:embed] | //v:imagedata[@r:id]", ns);
            foreach (XmlNode image in nodes)
                for (XmlNode parent = image.ParentNode; parent != null; parent = parent.ParentNode)
                    if (parent.LocalName == "AlternateContent" &&
                        parent.NamespaceURI == "http://schemas.openxmlformats.org/markup-compatibility/2006")
                        throw new InvalidOperationException("The template contains an unsupported alternate image representation.");
            return nodes;
        }

        private static string RelationshipId(XmlElement node)
        {
            return node.GetAttribute(node.LocalName == "blip" ? "embed" : "id", OfficeRel);
        }

        private static XmlElement FindRelationship(XmlDocument xml, string id)
        {
            if (xml.DocumentElement.LocalName != "Relationships" || xml.DocumentElement.NamespaceURI != PackageRel)
                throw new InvalidOperationException("Invalid image relationships.");
            foreach (XmlNode child in xml.DocumentElement.ChildNodes)
            {
                XmlElement element = child as XmlElement;
                if (element != null && element.LocalName == "Relationship" && element.NamespaceURI == PackageRel &&
                    element.GetAttribute("Id") == id)
                    return element;
            }
            return null;
        }

        private static void EnsureUniqueEntries(ZipArchive archive)
        {
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            long total = 0;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (!names.Add(entry.FullName))
                    throw new InvalidOperationException("The template contains duplicate package entries.");
                if (entry.Length > 256L * 1024 * 1024 - total)
                    throw new InvalidOperationException("The expanded template is too large.");
                total += entry.Length;
            }
        }

        private static byte[] ReadEntry(ZipArchive archive, string name, long limit)
        {
            ZipArchiveEntry entry = archive.GetEntry(name);
            if (entry == null || entry.Length > limit)
                throw new InvalidOperationException("Missing or oversized document part: " + name);
            using (Stream input = entry.Open())
            using (MemoryStream result = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (result.Length + count > limit)
                        throw new InvalidOperationException("Oversized document part: " + name);
                    result.Write(buffer, 0, count);
                }
                return result.ToArray();
            }
        }

        private static XmlDocument ReadXml(ZipArchive archive, string name)
        {
            byte[] data = ReadEntry(archive, name, 8L * 1024 * 1024);
            XmlDocument xml = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            XmlReaderSettings settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using (MemoryStream stream = new MemoryStream(data))
            using (XmlReader reader = XmlReader.Create(stream, settings))
                xml.Load(reader);
            if (xml.DocumentElement == null)
                throw new InvalidOperationException("Invalid document part: " + name);
            return xml;
        }

        private static void EnsurePngType(XmlDocument xml)
        {
            if (xml.DocumentElement.LocalName != "Types" || xml.DocumentElement.NamespaceURI != ContentTypes)
                throw new InvalidOperationException("Invalid document content types.");
            foreach (XmlNode child in xml.DocumentElement.ChildNodes)
            {
                XmlElement element = child as XmlElement;
                if (element != null && element.LocalName == "Default" && element.NamespaceURI == ContentTypes &&
                    String.Equals(element.GetAttribute("Extension"), "png", StringComparison.OrdinalIgnoreCase))
                {
                    if (element.GetAttribute("ContentType") != "image/png")
                        throw new InvalidOperationException("The template has an incompatible PNG content type.");
                    return;
                }
            }
            XmlElement addition = xml.CreateElement("Default", ContentTypes);
            addition.SetAttribute("Extension", "png");
            addition.SetAttribute("ContentType", "image/png");
            xml.DocumentElement.AppendChild(addition);
        }

        private static void WriteXml(ZipArchive archive, string name, XmlDocument xml)
        {
            ZipArchiveEntry previous = archive.GetEntry(name);
            if (previous != null) previous.Delete();
            ZipArchiveEntry entry = archive.CreateEntry(name);
            XmlWriterSettings settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false };
            using (Stream output = entry.Open())
            using (XmlWriter writer = XmlWriter.Create(output, settings))
                xml.Save(writer);
        }
    }
}
