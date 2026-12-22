$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
$report = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\WordReport.cs') -Raw -Encoding UTF8
$swap = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\DocxPictureSwap.cs') -Raw -Encoding UTF8
$hash = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\ImageHash.cs') -Raw -Encoding UTF8
$form = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\TemplateSwapForm.cs') -Raw -Encoding UTF8
$client = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\DeepSeekReport.cs') -Raw -Encoding UTF8
$settings = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\DeepSeekSettings.cs') -Raw -Encoding UTF8
$tests = @'
namespace SundialityCapture
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.IO;
    using System.IO.Compression;
    using System.Reflection;
    using System.Threading;
    using System.Windows.Forms;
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

        private static byte[] Gradient(bool reverse)
        {
            using (Bitmap image = new Bitmap(180, 160))
            using (Graphics graphics = Graphics.FromImage(image))
            using (MemoryStream output = new MemoryStream())
            {
                for (int x = 0; x < 9; x++)
                {
                    int value = (reverse ? 8 - x : x) * 31;
                    using (Brush brush = new SolidBrush(Color.FromArgb(value, value, value)))
                        graphics.FillRectangle(brush, x * 20, 0, 20, 160);
                }
                image.Save(output, ImageFormat.Png);
                return output.ToArray();
            }
        }

        private static void TestLocalSelection(string directory, byte[] original, byte[] candidate)
        {
            string originalPath = Path.Combine(directory, "hash-original.png");
            string candidatePath = Path.Combine(directory, "hash-candidate.png");
            string copyPath = Path.Combine(directory, "hash-candidate-copy-" + new string('W', 48) + ".png");
            string documentPath = Path.Combine(directory, "hash-template.docx");
            File.WriteAllBytes(originalPath, original);
            File.WriteAllBytes(candidatePath, candidate);
            File.WriteAllBytes(copyPath, candidate);
            WordReport.Save("Template", new string[] { originalPath, originalPath }, documentPath);
            SynchronizationContext previous = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                using (TemplateSwapForm form = new TemplateSwapForm(new string[] { candidatePath, copyPath }))
                {
                    BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    Type type = typeof(TemplateSwapForm);
                    Button selectAll = (Button)type.GetField("selectAll", flags).GetValue(form);
                    Button clearSelection = (Button)type.GetField("clearSelection", flags).GetValue(form);
                    Assert(!selectAll.Enabled && !clearSelection.Enabled, "Selection buttons should be disabled without pictures.");
                    type.GetMethod("SetTemplate", flags).Invoke(form, new object[] { DocxPictureSwap.Load(documentPath) });
                    type.GetMethod("SuggestLocal", flags).Invoke(form, new object[] { form, EventArgs.Empty });
                    FieldInfo busy = type.GetField("busy", flags);
                    DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                    while ((bool)busy.GetValue(form) && DateTime.UtcNow < deadline)
                    {
                        Application.DoEvents();
                        Thread.Sleep(10);
                    }
                    Assert(!(bool)busy.GetValue(form), "Local matching did not finish.");
                    System.Collections.IList rows = (System.Collections.IList)type.GetField("rows", flags).GetValue(form);
                    object row = rows[0];
                    CheckBox include = (CheckBox)row.GetType().GetField("Include").GetValue(row);
                    ComboBox choice = (ComboBox)row.GetType().GetField("Choice").GetValue(row);
                    object secondRow = rows[1];
                    CheckBox secondInclude = (CheckBox)secondRow.GetType().GetField("Include").GetValue(secondRow);
                    ComboBox secondChoice = (ComboBox)secondRow.GetType().GetField("Choice").GetValue(secondRow);
                    Assert(choice.SelectedIndex == 1, "The nearest candidate was not selected in the dropdown.");
                    int longNameWidth = TextRenderer.MeasureText(choice.GetItemText(choice.Items[2]), choice.Font).Width;
                    Assert(choice.Width >= Math.Min(Screen.FromControl(form).WorkingArea.Width, longNameWidth),
                        "The closed dropdown is too narrow for the candidate filename.");
                    Assert(choice.DropDownWidth >= Math.Min(Screen.FromControl(choice).WorkingArea.Width, longNameWidth),
                        "The dropdown is too narrow for the candidate filename.");
                    choice.SelectedIndex = 2;
                    ToolTip toolTip = (ToolTip)type.GetField("choiceToolTip", flags).GetValue(form);
                    Assert(toolTip.GetToolTip(choice) == choice.GetItemText(choice.Items[2]),
                        "The selected filename is not available in the tooltip.");
                    choice.SelectedIndex = 1;
                    MethodInfo click = typeof(Control).GetMethod("OnClick", flags);
                    click.Invoke(clearSelection, new object[] { EventArgs.Empty });
                    Assert(!include.Checked && !secondInclude.Checked, "Deselect all did not clear every checkbox.");
                    Assert(choice.SelectedIndex == 1 && secondChoice.SelectedIndex == 1, "Deselect all cleared matching choices.");
                    Assert(selectAll.Enabled && !clearSelection.Enabled, "Selection buttons were not updated after deselecting.");
                    include.Checked = true;
                    click.Invoke(selectAll, new object[] { EventArgs.Empty });
                    Assert(include.Checked && secondInclude.Checked, "Select all did not check every checkbox.");
                    Assert(!selectAll.Enabled && clearSelection.Enabled, "Selection buttons were not updated after selecting.");
                    type.GetMethod("SetBusy", flags).Invoke(form, new object[] { true });
                    Assert(!selectAll.Enabled && !clearSelection.Enabled, "Selection buttons should be disabled while busy.");
                    type.GetMethod("SetBusy", flags).Invoke(form, new object[] { false });
                    secondInclude.Checked = false;
                    include.Checked = false;
                    IDictionary<int, byte[]> replacements =
                        (IDictionary<int, byte[]>)type.GetMethod("BuildReplacements", flags).Invoke(form, null);
                    Assert(replacements.Count == 0, "An unchecked picture was included for replacement.");
                    include.Checked = true;
                    replacements = (IDictionary<int, byte[]>)type.GetMethod("BuildReplacements", flags).Invoke(form, null);
                    Assert(replacements.Count == 1, "A checked picture with a suggestion was not included for replacement.");
                }
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
        }

        public static void Run()
        {
            byte[] ascending = Gradient(false);
            byte[] descending = Gradient(true);
            ImageHashMatch hashMatch = ImageHash.Match(new byte[][] { ascending }, new byte[][] { descending, ascending })[0];
            Assert(hashMatch.Candidate == 1 && hashMatch.Distance == 0 && !hashMatch.Tied,
                "Local matching did not select the identical image.");
            hashMatch = ImageHash.Match(new byte[][] { ascending }, new byte[][] { ascending, ascending })[0];
            Assert(hashMatch.Tied && hashMatch.Candidate == 0, "Ties must select the first candidate.");
            hashMatch = ImageHash.Match(new byte[][] { ascending }, new byte[][] { descending })[0];
            Assert(hashMatch.Distance > 10 && hashMatch.Candidate == 0,
                "The closest candidate must be returned even for dissimilar images.");
            bool invalidImage = false;
            try { ImageHash.Match(new byte[][] { new byte[] { 1, 2 } }, new byte[][] { ascending }); }
            catch (ArgumentException) { invalidImage = true; }
            Assert(invalidImage, "Invalid images must fail local matching.");
            string dir = Path.Combine(Path.GetTempPath(), "SundialitySwapTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                TestLocalSelection(dir, ascending, descending);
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
Add-Type -TypeDefinition ($report + "`n" + $swap + "`n" + $hash + "`n" + $form + "`n" + $client + "`n" + $settings + "`n" + $tests) -ReferencedAssemblies System.Windows.Forms, System.Drawing, System.Security, System.Web.Extensions, System.IO.Compression, System.Xml, System.Core
[SundialityCapture.DocxPictureSwapTests]::Run()
Write-Output 'Word template picture replacement tests passed.'
