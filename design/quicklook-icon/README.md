# SigXorQuickLook 应用图标

SigXorQuickLook 的品牌应用图标：蓝色圆角方底 + 白色放大镜，镜片里有两行浅蓝文本线，表示「快速查看文件内容」。

`SigXorQuickLook/Resources/icon.ico` 由本目录的 `quicklook-icon.svg` 渲染生成。

## 文件

| 文件 | 说明 |
|------|------|
| `quicklook-icon.svg` | 矢量源文件（1024×1024 画布） |
| `quicklook-icon.ico` | 多尺寸图标（16 / 24 / 32 / 48 / 64 / 128 / 256），与宿主资源一致 |
| `png/quicklook-{16,24,32,48,64,128,256}.png` | 各尺寸透明背景 PNG |
| `preview.png` | 256px 预览图 |

## 使用位置

- 任务栏 / exe 图标：`SigXorQuickLook.csproj` 的 `ApplicationIcon`
- 窗口图标与主窗口品牌图：`Views/MainWindow.xaml` 引用 `/Resources/icon.ico`
- 托盘图标：`App.xaml.cs` 的 `LoadTrayIcon()` 从内嵌 `/Resources/icon.ico` 读取
- 重新生成：运行 `scripts/generate-icon.ps1`
