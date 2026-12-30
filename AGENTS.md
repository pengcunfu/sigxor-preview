# AGENTS.md

给在本仓库工作的 AI 编码助手（Claude Code / Cursor / Codex 等）的说明，人类贡献者同样适用。
与 `Makefile`、`scripts/verify-version.ps1` 冲突时以脚本实际校验为准。

## 项目

**SigxorPreview**（显示名「燧岚预览」）：从燧岚工具箱（DevEnv）独立出来的 Windows 文件快速预览工具，纯 .NET（`net10.0-windows`）+ WebView2 实现：界面全部是嵌入 exe 的 HTML / CSS / JS SPA（`webassets/`），C# 只做后端服务与最小 WinForms 宿主窗口，不再使用 WPF / XAML。解决方案是 `SigxorPreview.slnx`。

- `SigxorPreview/`：.NET 宿主
  - `Core/`：纯逻辑（文件类型识别、编码检测、HexDocument、Office / RTF / ODF 解析、CSV、Markdown 渲染、预览历史、快捷键与屏幕几何）
  - `Backend/`：预览内容构建与交互后端（`PreviewController` 按文件类型生成网页渲染载荷、十六进制 / 文件夹 / Office 交互，`FolderSession`、`FontInspector`、`ImageDecoder`）
  - `Shell/`：WinForms 最小宿主（`WebShellWindow` 基类、`MainWindowForm`、`PreviewWindowForm`、WebView2 共享环境、`PreviewResourceServer` 响应 `ql-data.local` 资源请求、JSON 消息桥接）
  - `Services/`：空格预览服务、全局键盘钩子、设置、备份、更新器
  - `Infrastructure/`：数据目录、托盘、单实例、开机自启、崩溃日志
  - `webassets/`：嵌入 exe 的离线网页资产（`index.html`、`app.css`、`app.js`、`view-*.js`、`highlight.js`、`util.js`、`lib/` 第三方渲染库）
- `SigxorPreview.Tests/`：xunit 单元测试，引用宿主工程，只测纯函数 / 序列化 / 路径校验
- `scripts/`：发布、版本、安装包与图标生成脚本
- `installer/`：NSIS 安装脚本（须 UTF-8 with BOM）
- `design/`：应用图标设计源文件

## 常用命令

```bash
make run           # Debug 编译并启动
make build         # Release 全量构建
make test          # 单元测试
make verify        # 校验 VERSION / csproj / CHANGELOG 一致
make publish       # 单文件发布 -> publish/win-x64/
make installer     # NSIS 安装包 -> publish/installer/（先 publish，需 makensis）
make bump-version  # 递增补丁版本并同步 VERSION / csproj / CHANGELOG
make release       # verify 后打 v<版本> 标签并推送
make clean         # 清理构建产物
```

## 硬性约定

1. **提交信息用中文**：`类型: 标题` 加详细正文，类型用 `功能:` `修复:` `重构:` `性能:` `文档:` `样式:` `测试:` `杂项:`；**绝不添加 AI 署名**（`Co-Authored-By:`、`Generated with ...`、`Signed-off-by:`）。
2. **`Makefile` 保持纯 ASCII**：`LC_ALL=C grep -c '[^ -~\t]' Makefile` 必须为 `0`，中文写进脚本或文档。
3. **版本号三处同改**：`VERSION`、`SigxorPreview/SigxorPreview.csproj`（`Version` / `AssemblyVersion` / `FileVersion` / `InformationalVersion`）、`CHANGELOG.md`；改完跑 `make verify`。
4. **数据目录**：用户数据在 `文档\FNSoftware\SigxorPreview\`（`settings.json`、`Backups\`、`WebView2\`、`WebAssets\`、`Tools\`、`Logs\`、`PreviewCache\`、`crash.log`）；不要写到 `%LOCALAPPDATA%`。首次启动只读导入改名前的 `文档\FNSoftware\SigxorQuickLook\settings.json`，再回退到更早的 `文档\FNSoftware\SigXorQuickLook\settings.json` 与旧 `文档\FNSoftware\SigXor\settings.json`（不改动、不删除旧目录）。
5. **品牌**：产品 / 程序集 / 进程 / 产物名为 `SigxorPreview`；命名空间根 `SigxorPreview`。面向用户的显示名（窗口标题、托盘提示、气泡、安装程序与快捷方式）为「燧岚预览」；开始菜单目录统一用无空格的 `SigxorPreview`，目录内只放「燧岚预览」一个启动快捷方式（开始菜单搜索按可执行文件去重，不再建英文搜索别名快捷方式）；安装与卸载清理旧显示名「燧岚快速预览」、旧英文别名「Sigxor Quick Look」、旧标识 `SigxorQuickLook` 与更早的 `SigXorQuickLook` / `SigXor Quick Look` 遗留的开始菜单目录、快捷方式、安装目录、自启值与卸载项（`BRAND-08`）。
6. **界面结构**：全部界面由 WebView2 承载的 SPA 绘制（`webassets/index.html?mode=main|preview`）；主窗口 `MainWindowForm`（标准 WinForms 边框）与预览浮窗 `PreviewWindowForm`（无边框置顶，标题栏在 HTML 内，拖动 / 置顶 / 小窗经消息由 C# 执行）只做宿主。工程只开启 `UseWindowsForms`（`UseWPF=false`），托盘使用 WinForms `NotifyIcon`，WinForms 的隐式 using 已移除，需要时显式写 `using System.Windows.Forms;`。
7. **WebView2 与 SPA 细则**：颜色只使用 `webassets/app.css` 的 CSS 变量（`:root` 浅色、`[data-theme="dark"]` 深色）；主题由 C# 在初始化状态与 `theme.changed` 事件里下发 `dark`，JS 设置 `data-theme`。宿主与网页用 `chrome.webview` 消息协议通信：JS→C# 为 `{id, method, params}` / `{id, ok, result|error}`，C#→JS 为 `{cid, method, params}` / `{cid, ok, result}` 或事件 `{event, data}`。C# 处理器异常会写入 `crash.log`；JS 侧异常只在 DevTools 控制台，排查看自检探针。
8. **自检探针**：`SigxorPreview.exe --preview-check [报告路径]` 跑三组检查（窗口与 SPA 加载、预览内容渲染、主题切换），覆盖主窗口 / 预览窗开关重开最小化、文本保存回写、Markdown 渲染、十六进制后端交互、Office 双引擎、文件夹导航等；改动视图、资源或桥接协议后必须跑一遍。
9. **服务层逻辑改动配测试**：格式化断言锁 `InvariantCulture`；一个被测类型一个文件。
10. **空格预览与热键**：全局低级键盘钩子由 `GlobalHotkeyService` 安装，15 秒看门狗定时重挂；预览 / 关闭键都是单键，带 `Alt` / `Ctrl` / `Win` 时直接放行；录制 / 编辑输入框内不拦截（预览窗输入焦点与编辑模式由网页经 `preview.focusState` 上报）。资源管理器选中项走 `ExplorerSelectionService`（Win11 多标签按 z 序匹配当前标签页），桌面走 `DesktopSelectionService`。
11. **WebAssets 与 WebView2 资源**：`webassets` 是嵌入 exe 的 `EmbeddedResource`（`LogicalName="webassets/..."`），运行时由 `WebAssets` 按内容指纹解压到数据目录 `WebAssets\{指纹}`；WebView2 用户数据目录为数据目录 `WebView2\`。`app.local` 映射到 WebAssets 目录；`ql-data.local` 不映射文件夹、由 `WebResourceRequested` 响应（raw / text / render / table / entries / blob，含 Range 与 CORS）；`content.local` 动态映射当前文件所在目录（Markdown 相对图片、本地网页 iframe）。不要改成复制到输出目录——WebView2 虚拟主机映射只接受真实目录。
    - 视频兜底转码：`tools\ffmpeg.exe`（精简 LGPL 构建，见 `SigxorPreview/tools/README.md`）以 `EmbeddedResource`（`LogicalName="tools/ffmpeg.exe"`）嵌入，由 `BundledTools` 按指纹解压到数据目录 `Tools\`；网页端检测到 WebView2 无法解码（HEVC MOV、MKV、AVI、WMV 等）时经 `video.transcode` 交给 `Services/VideoTranscoder.cs` 转成 H.264 + AAC 的 MP4，缓存于 `PreviewCache\Video\`，进度经 `video.transcodeProgress` 事件推送。
12. **自动更新**：`Services/UpdateService.cs` 读取 `https://github.com/pengcunfu/sigxor-preview/releases/latest/download/latest.json`（静态地址，`SIGXORPREVIEW_UPDATE_MANIFEST` 可覆盖用于联调）；`Services/Updater.cs` 以 `--updater apply|rollback` 第二进程运行，备份为 `exe.bak`，新版本启动后写 `.update_ok`，30 秒看门狗未就绪自动回滚。`.github/workflows/release.yml` 在 `v*` 标签时校验版本、跑测试并发布单文件 exe、安装包与 `latest.json`。
13. **安装包**：`installer/SigxorPreview.nsi` 含中文，必须保存为 UTF-8 with BOM；每用户安装到 `%LOCALAPPDATA%\Programs\SigxorPreview`，卸载清除 HKCU Run 的 `SigxorPreview` 自启值；开始菜单目录为 `SigxorPreview`，只含「燧岚预览」一个启动快捷方式，不创建英文搜索别名快捷方式与卸载快捷方式（卸载走 Windows「设置 > 应用」）；桌面快捷方式为可选组件且默认不勾选；安装与卸载清理旧显示名、旧卸载快捷方式、历史桌面快捷方式，以及旧标识 `SigxorQuickLook` 与更早的 `SigXorQuickLook` 遗留的开始菜单目录、快捷方式、安装目录、自启值与卸载项（`BRAND-08`）。
