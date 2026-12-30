# Changelog

本文件记录各版本变更。发布新版本时请在此补充条目，并打 Git 标签（如 `v0.1.0`）触发 Release 工作流。

格式基于 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)。

## [Unreleased]

### Fixed
- 视频预览无法显示画面（仅有声音）：WebView2 不能直接解码 HEVC 编码的 MOV 以及 MKV / AVI / WMV 等容器时，自动调用内置 ffmpeg 转码为 H.264 + AAC 的 MP4 后播放，结果缓存到 `PreviewCache\Video` 并在界面显示转码进度

### Changed
- 产品中文显示名由「燧岚快速预览」改为「燧岚预览」（窗口标题、托盘提示、气泡、主界面与安装程序）
- 开始菜单目录统一为无空格的 `SigXorQuickLook`，目录内同时创建「燧岚预览」与「SigXor QuickLook」两个快捷方式，开始菜单搜索任一名称都能找到；安装与卸载同步清理旧版「燧岚快速预览」快捷方式
- 界面整体改用 WebView2 重做：移除 WPF / XAML / AvalonEdit / 自定义 HexEditor 控件，改为 WinForms 最小宿主窗口 + 内嵌离线 SPA（HTML / CSS / JS）
- 主窗口（首页 / 设置 / 关于）与预览浮窗外壳（标题栏、拖动、置顶、小窗）改由网页绘制，通过 `chrome.webview` 消息协议与 .NET 后端通信
- 全部内容视图在 SPA 内重写：文本 / 代码高亮编辑、Markdown 源码 / 渲染、本地网页源码 / iframe 渲染、十六进制虚拟滚动编辑、图片缩放、音频 / 视频播放器、PDF、SVG、字体预览、CSV / 压缩包虚拟表格、文件夹导航、Office 结构化 + 网页双引擎
- 预览资源经 `ql-data.local` 虚拟域由 `WebResourceRequested` 提供（raw / text / render / table / entries / blob，支持 Range 与 CORS）；Markdown 相对图片与本地网页通过 `content.local` 目录映射解析
- 自检探针 `--quicklook-check` 改为基于 WebView2 窗口与网页 DOM 断言，新增文本保存回写、Markdown 渲染、十六进制后端交互、Word / Excel 双引擎与文件夹导航检查

## [0.1.0] - 2026-12-28

### Added
- 从燧岚工具箱（DevEnv）独立出文件快速预览功能，新建纯 WPF 项目 SigXorQuickLook（显示名「燧岚快速预览」）
- 保留空格预览浮窗：资源管理器 / 桌面选中文件后按预览键弹出浮窗，Esc 关闭，← / → 与标题栏箭头切换浏览历史，支持置顶与「小窗」模式
- 保留全部 13 种内容类型与文件夹预览：文本 / 代码（AvalonEdit 编辑与保存）、图片、SVG、压缩包、CSV、字体、Office（结构化 + 网页双引擎）、Markdown（源码 / 渲染）、网页（源码 / 渲染）、音频、视频、PDF、十六进制编辑（HexEditor）
- 原生 WPF 主窗口：预览按键、文本 / 十六进制字号、每行字节数、保存前自动备份、自动换行、开机自启、托盘行为、深色主题与更新设置
- 托盘图标与气泡通知、单实例唤醒与命令行文件转发、全局低级键盘钩子与看门狗、WebView2 宿主常驻池
- 数据目录为 文档\FNSoftware\SigXorQuickLook（设置、备份、WebView2、WebAssets、日志、预览缓存）；首次启动只读导入 文档\FNSoftware\SigXor\settings.json 的预览设置
- 内置检查更新与自动更新：启动后静默检查 GitHub Releases，下载并校验 SHA256 后由内嵌 `--updater` 更新器替换 exe 并重启，30 秒看门狗自动回滚，也支持手动回滚
- 自检探针 `--quicklook-check`：窗口 / 视图加载、预览内容渲染、主题切换三组检查
- 版本管理三处同步（VERSION / csproj / CHANGELOG）、bump-version / verify-version 脚本、GitHub Actions 发布流水线与 NSIS 安装脚本
