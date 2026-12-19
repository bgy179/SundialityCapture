# Sundiality Capture

Windows 桌面截图工具，无需安装额外软件。

## 使用

1. 将整个文件夹复制到 Windows 10 或 Windows 11。
2. 双击 `Start.bat` 启动。
3. 点击“区域截图”，拖动鼠标选择区域；按 Esc 取消。也可以点击“全屏截图”截取所有显示器。
4. 终端长截图：点击“区域截图”后，单击 Xshell 终端中要开始截图的文字行。程序尝试从该行滚动截取到缓冲区底部，随后可预览、拖动选择裁剪区域并保存；截图期间可按住 Esc 取消。后续命令也会包含在图片中。
5. 截图保存为 PNG，并显示在窗口中。双击文件名可重命名，双击缩略图打开图片，或点击“打开保存文件夹”查看文件。
6. 选中缩略图后，可点击“重命名”修改文件名（需保留 `.png` 扩展名），或点击“删除”并确认永久删除文件。

图片保存在当前用户的“图片”文件夹下的 `SundialityCapture` 文件夹中。列表仅包含本次运行截取的图片；关闭程序不会删除已保存的图片。

终端长截图是实验功能，面向 Xshell 7/8，但尚未在实际 Xshell 上验证。它依赖终端控件同时提供 Windows UI Automation 的文本和滚动接口；如果接口不可用，会提示失败，不会通过模拟鼠标滚轮向远程程序发送输入。请将终端内容区完整放在同一显示器内，并在截图期间保持窗口可见、不要操作或改变输出。画面变化、遮挡或拼接不确定时会中止；程序会尝试恢复原来的滚动和置顶状态。长截图上限为 24000 像素高和 1600 万像素。

程序使用 Windows 自带的 Windows PowerShell 5.1 和 .NET Framework Windows Forms。请保留启动文件、`SundialityCapture.cs`、`TerminalCapture.cs` 和 `TerminalStitching.cs` 在同一文件夹内。如果系统策略禁止运行 PowerShell 脚本，请联系系统管理员。

程序窗口和任务栏使用内置的截图图标，无需额外的图标文件。

开发时可使用 .NET 8 SDK 运行 `dotnet run --project tests/TerminalStitching.Tests.csproj`，模拟验证拼接与滚动恢复；模拟不能替代 Windows 和 Xshell 实测。
