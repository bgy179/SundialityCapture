# Sundiality Capture

## macOS

The native macOS version requires macOS 13 or later and the Apple Command Line Tools.
On the target Mac, build it in Terminal:

```sh
bash macos/build.sh
open "macos/build/Sundiality Capture.app"
```

The build is locally ad-hoc signed, not notarized for distribution. Screen capture
requires permission under System Settings > Privacy & Security > Screen & System
Audio Recording; grant permission and restart the app if prompted. Rebuilding
can require granting permission again. Region capture uses the macOS selection
tool (Escape cancels); Full Screen combines all active displays into one PNG.
On mixed-resolution displays, the combined image uses the highest display scale.
Images are saved in `~/Pictures/SundialityCapture` and only captures from the
current session appear in the list. Command-click or Shift-click to select;
double-click an image to open it. Rename and permanent deletion use the toolbar.

DeepSeek Report supports the same template, message editing, selection and
local Word export as the Windows version described below. Click **DeepSeek
Settings** in the app, enter the API key and click **Save**. The key is stored
in the macOS Keychain, not in a configuration file; the same screen can replace
or delete it. macOS may ask for permission to access the Keychain. The saved key
takes precedence over the optional `DEEPSEEK_API_KEY` environment variable;
after deleting the saved key, the environment variable is still used if set.

The experimental Windows Xshell terminal long capture is not available on macOS.
To run the macOS automated tests: `bash macos/tests/run.sh`.

## Replace pictures in a Word template

On either platform, select the candidate screenshots in the main window and
click **Replace Template Pictures**. Open a `.docx` template to automatically
run offline perceptual-hash matching on all its pictures. You can change which
template pictures are checked and choose **Suggest matches locally** to run it
again, or choose **Suggest matches with DeepSeek** and confirm the upload.
Use **Select all** or **Deselect all** to change all template-picture checkboxes
at once without clearing their existing matches.
On Windows, the replacement selector widens for longer filenames. Scroll the
picture list horizontally if needed, or hover over a selected replacement to
see its filename.
Only checked template pictures are replaced when saving; unchecking a picture
leaves it unchanged even if it already has a suggestion. Review and adjust
suggestions before saving a separate `.docx` file. You can also select
replacements manually, reuse a screenshot, or leave pictures unchanged. The
original template is not modified. After saving, choose whether to open the
updated document in the system's default `.docx` app for editing.

Local matching uses a 64-bit difference hash; it requires no model or network
access. It selects the nearest candidate for each picture and shows its hash
similarity and distance. If candidates are tied, the first is selected and
the tie is marked. There is no minimum similarity, and the same candidate can
be selected more than once. Similar-looking screens or different text can
produce misleading scores, so review every replacement. Unsupported images
cause local matching to fail without changing the current selections.

When DeepSeek matching is chosen, only checked template pictures and the selected
candidate screenshots are sent to DeepSeek; do not upload sensitive information without authorization. Model
usage may incur charges. The feature replaces embedded images in the main
document, headers, and footers; it does not edit the text. Existing image
dimensions and cropping are retained, so screenshots with different aspect
ratios may be stretched or cropped. Linked images and alternate image
representations are not supported. The existing DeepSeek Report feature is
separate and still creates a new document rather than preserving the template.

## Windows

Windows desktop capture tool with no additional software required.

## Usage

1. Copy the entire folder to Windows 10 or Windows 11.
2. Double-click `Start.bat` to start the application.
3. Click "Region Capture" and drag to select an area, or press Esc to cancel. Click "Full Screen" to capture all monitors. The app restores its previous window size, position, and maximized state afterward.
4. For a terminal long capture, click "Region Capture" and then click a text line in Xshell where the capture should begin. The application scrolls from that line to the bottom of the buffer, then provides a preview where you can select a crop area and save the image. Hold Esc during capture to cancel. Subsequent terminal output will be included in the image.
5. Captures are saved as PNG files and shown in the window. Double-click a file name to rename it, double-click a thumbnail to open it, or click "Open Save Folder" to view files.
6. With a thumbnail selected, click "Rename" to change the file name (keep the `.png` extension), or click "Delete" and confirm permanent deletion.
7. Click "DeepSeek Settings", enter your API key, and click "Save". The key is encrypted with Windows Data Protection for the current user and stored in `HKEY_CURRENT_USER\Software\SundialityCapture`; you can replace or delete it in the same window. The saved key takes precedence over the optional `DEEPSEEK_API_KEY` environment variable, which is still used if no key is saved.
8. To create a report with DeepSeek, Ctrl-click or Shift-click thumbnails to select images, click "DeepSeek Report", choose a Word template (`.doc` or `.docx`), and edit the full DeepSeek message. Images are sent in thumbnail list order. Confirm the upload to generate report text, which can be edited and saved as text or Markdown. "Save Word..." creates a new `.docx` locally with the report text followed by the selected images in list order.

The Word template, selected images, and message are sent to DeepSeek. Do not send sensitive information unless you are authorized to do so. The template is uploaded for rich-layout parsing with an expiration of one hour; parsing and model usage may incur charges. The feature uses the `deepseek-flash` API, not the DeepSeek website. The API returns text, not a Word file; local Word export creates a new `.docx` and does not preserve the template's formatting or place images at locations mentioned in the text. DeepSeek parses the template and may not recognize every element; generated text should be reviewed. Each image must be at most 32 MiB and no side may exceed 8,192 pixels (4,096 when selecting 15 or more images); the encoded request must fit within 48 MiB. Other DeepSeek limits also apply.

Images are saved in the `SundialityCapture` folder under the current user's Pictures folder. The list contains only images captured during this run; closing the application does not delete saved images.

Terminal long capture is experimental and intended for Xshell 7/8, but it has not yet been validated on a real Xshell installation. It requires the terminal control to provide both Windows UI Automation text and scrolling interfaces. If these interfaces are unavailable, the application reports a failure and does not simulate mouse-wheel input to the remote application. Keep the complete terminal content area on one monitor and leave the window visible during capture without operating it or changing its output. Capture stops if the screen changes, becomes obscured, or cannot be stitched reliably. The application attempts to restore the original scroll position and always-on-top state. Long captures are limited to 24,000 pixels high and 16 million pixels.

The application uses the Windows-provided Windows PowerShell 5.1 and .NET Framework Windows Forms. Keep the startup files and all `.cs` files in the same folder. If system policy prevents PowerShell scripts from running, contact the system administrator.

The application window and taskbar use the built-in capture icon; no additional icon file is required.

During development, use the .NET 8 SDK and run `dotnet run --project tests/TerminalStitching.Tests.csproj` to simulate stitching and scroll restoration. The simulation cannot replace real-world testing on Windows and Xshell. On Windows, run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests\DeepSeekSettings.Tests.ps1`, `tests\WordReport.Tests.ps1`, and `tests\DocxPictureSwap.Tests.ps1` to test protected key storage and Word export and replacement. Run `powershell.exe -STA -NoProfile -ExecutionPolicy Bypass -File tests\MainForm.Tests.ps1` to test window placement restoration.
