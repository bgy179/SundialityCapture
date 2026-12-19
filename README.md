# Sundiality Capture

Windows 桌面截图工具，无需安装额外软件。

## 使用

1. 将整个文件夹复制到 Windows 10 或 Windows 11。
2. 双击 `Start.bat` 启动。
3. 点击“区域截图”，拖动鼠标选择区域；按 Esc 取消。也可以点击“全屏截图”截取所有显示器。
4. 截图自动保存为 PNG，并显示在窗口中。双击文件名可重命名，双击缩略图打开图片，或点击“打开保存文件夹”查看文件。
5. 选中缩略图后，可点击“重命名”修改文件名（需保留 `.png` 扩展名），或点击“删除”并确认永久删除文件。

图片保存在当前用户的“图片”文件夹下的 `SundialityCapture` 文件夹中。列表仅包含本次运行截取的图片；关闭程序不会删除已保存的图片。

程序使用 Windows 自带的 Windows PowerShell 5.1 和 .NET Framework Windows Forms。请保留启动文件和 `SundialityCapture.cs` 在同一文件夹内。如果系统策略禁止运行 PowerShell 脚本，请联系系统管理员。

程序窗口和任务栏使用内置的截图图标，无需额外的图标文件。
