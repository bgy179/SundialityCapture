# Sundiality Capture

Windows desktop capture tool with no additional software required.

## Usage

1. Copy the entire folder to Windows 10 or Windows 11.
2. Double-click `Start.bat` to start the application.
3. Click "Region Capture" and drag to select an area, or press Esc to cancel. Click "Full Screen" to capture all monitors.
4. For a terminal long capture, click "Region Capture" and then click a text line in Xshell where the capture should begin. The application scrolls from that line to the bottom of the buffer, then provides a preview where you can select a crop area and save the image. Hold Esc during capture to cancel. Subsequent terminal output will be included in the image.
5. Captures are saved as PNG files and shown in the window. Double-click a file name to rename it, double-click a thumbnail to open it, or click "Open Save Folder" to view files.
6. With a thumbnail selected, click "Rename" to change the file name (keep the `.png` extension), or click "Delete" and confirm permanent deletion.

Images are saved in the `SundialityCapture` folder under the current user's Pictures folder. The list contains only images captured during this run; closing the application does not delete saved images.

Terminal long capture is experimental and intended for Xshell 7/8, but it has not yet been validated on a real Xshell installation. It requires the terminal control to provide both Windows UI Automation text and scrolling interfaces. If these interfaces are unavailable, the application reports a failure and does not simulate mouse-wheel input to the remote application. Keep the complete terminal content area on one monitor and leave the window visible during capture without operating it or changing its output. Capture stops if the screen changes, becomes obscured, or cannot be stitched reliably. The application attempts to restore the original scroll position and always-on-top state. Long captures are limited to 24,000 pixels high and 16 million pixels.

The application uses the Windows-provided Windows PowerShell 5.1 and .NET Framework Windows Forms. Keep the startup files, `SundialityCapture.cs`, `TerminalCapture.cs`, and `TerminalStitching.cs` in the same folder. If system policy prevents PowerShell scripts from running, contact the system administrator.

The application window and taskbar use the built-in capture icon; no additional icon file is required.

During development, use the .NET 8 SDK and run `dotnet run --project tests/TerminalStitching.Tests.csproj` to simulate stitching and scroll restoration. The simulation cannot replace real-world testing on Windows and Xshell.
