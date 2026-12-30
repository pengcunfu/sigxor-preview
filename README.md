# SigxorPreview

Windows 上的文件快速预览工具：在资源管理器或桌面选中文件后按空格，弹出 Quick Look 式浮窗快速查看内容。纯 .NET（`net10.0-windows`）+ WebView2 实现：界面全部是 WebView2 内的离线 HTML / CSS / JS 单页应用，C# 负责文件解析、全局热键、托盘、更新等后端服务与最小 WinForms 窗口宿主。面向用户的显示名为「燧岚预览」。

## 特性

- **空格预览**：全局低级键盘钩子捕获预览键（默认空格），资源管理器 / 桌面选中文件后弹出浮窗；再按空格或 Esc 关闭，换了选中项直接切换预览；输入框内与带修饰键的组合键自动放行。
- **13 种内容类型**：文本 / 代码（编辑与保存、语法高亮、Ctrl + 滚轮缩放字号）、图片（缩放 / 适配 / 滚动）、SVG、压缩包、CSV、字体（TTF / OTF / TTC / WOFF / WOFF2）、Office（结构化解析 + 网页渲染双引擎，PPT 可用本机 PowerPoint 导出整页画面）、Markdown（源码 / 渲染）、本地网页（源码 / 渲染）、音频、视频、PDF、十六进制编辑（搜索 / 跳转 / 插入 / 保存）。
- **文件夹预览**：目录导航（后退 / 前进 / 上级 / 刷新 / 路径输入）、文件列表，双击进入子目录或打开文件，预览历史可返回文件夹。
- **浏览历史与小窗**：← / → 或标题栏箭头切换浏览历史；可切换置顶或「小窗」固定到鼠标所在屏右上角。
- **主窗口**：预览按键、文本 / 十六进制字号、每行字节数、保存前自动备份、自动换行、开机自启、托盘行为、深色主题与更新设置。
- **托盘常驻**：关闭主窗口默认隐藏到托盘；托盘菜单支持显示主窗口、打开文件预览、检查更新与退出。
- **自动更新**：启动后静默检查 GitHub Release 的 `latest.json`，有新版本时确认并下载（SHA256 校验）；内嵌更新器原地替换 exe 并重启，30 秒看门狗自动回滚，也支持手动回滚。

## 目录

| 目录 | 说明 |
|------|------|
| `SigxorPreview/` | .NET 宿主：`Core/` 纯逻辑、`Backend/` 预览内容与交互后端、`Shell/` WinForms 宿主窗口与 WebView2 桥接、`Services/`、`Infrastructure/`、`webassets/` 离线 SPA 与渲染库 |
| `SigxorPreview.Tests/` | xunit 单元测试（更新清单、设置规整与导入、预览历史、文件类型识别、十六进制、CSV、编码检测） |
| `scripts/` | 版本校验、递增、发布、NSIS 安装包、停止进程与图标生成脚本 |
| `installer/` | NSIS 安装脚本（按用户安装，兼容内置自更新器） |
| `design/` | 应用图标源文件 |

数据目录：`文档\FNSoftware\SigxorPreview\`（`settings.json`、`Backups\`、`WebView2\`、`WebAssets\`、`Logs\`、`PreviewCache\`、`crash.log`）。

首次启动会尝试从改名前的 `文档\FNSoftware\SigxorQuickLook\settings.json`、更早的 `文档\FNSoftware\SigXorQuickLook\settings.json` 或旧 `文档\FNSoftware\SigXor\settings.json` 只读导入字体、十六进制与预览按键设置；导入后不再读取旧配置，旧目录保持不动。

## 常用命令

```bash
make run          # Debug 编译并启动
make build        # Release 编译整个解决方案
make test         # 单元测试
make verify       # 校验 VERSION / csproj / CHANGELOG 一致
make publish      # 单文件发布 -> publish/win-x64/
make installer    # NSIS 安装包 -> publish/installer/（需 NSIS 3.x）
make bump-version # 递增补丁版本并同步 VERSION / csproj / CHANGELOG
make release      # 校验版本后打 v<版本> 标签并推送，触发 GitHub Actions 发布
make clean        # 清理构建产物
```

## 自检

```powershell
SigxorPreview.exe --preview-check %TEMP%\preview-check.txt
```

一次跑完窗口与 SPA 加载、预览内容渲染（含文本保存、Markdown 渲染、十六进制、Office 双引擎、文件夹导航）与深浅主题切换三组探针。

## 系统要求

- Windows 10 / 11 x64
- .NET 10 Desktop Runtime（框架依赖发布）
- Microsoft Edge WebView2 Runtime（全部界面与离线渲染都依赖它）

## 许可

Apache-2.0，见 [LICENSE](LICENSE) 与 [NOTICE](NOTICE)。
