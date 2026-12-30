; SigxorPreview NSIS 安装脚本（NSIS 3.x，Unicode）
;
; 按用户安装（RequestExecutionLevel user，无需管理员）：默认装入
; %LOCALAPPDATA%\Programs\SigxorPreview。装在这里是因为内置自更新器会就地替换
; SigxorPreview.exe，安装目录必须对当前用户可写（Program Files 不可写）。
;
; 由 scripts/build-installer.ps1 调用，通过 /D 传入：
;   VERSION / VERSION4 / SRC_EXE / SRC_NOTICE / ICON_FILE / OUTFILE
; 本文件必须保存为 UTF-8 with BOM，否则 makensis 按 ANSI 解析中文会乱码。

Unicode true
ManifestDPIAware true

!ifndef VERSION
  !define VERSION "0.0.0"
!endif
!ifndef VERSION4
  !define VERSION4 "${VERSION}.0"
!endif
!ifndef SRC_EXE
  !define SRC_EXE "..\publish\win-x64\SigxorPreview.exe"
!endif
!ifndef SRC_NOTICE
  !define SRC_NOTICE "..\publish\win-x64\NOTICE"
!endif
!ifndef ICON_FILE
  !define ICON_FILE "..\SigxorPreview\Resources\icon.ico"
!endif
!ifndef OUTFILE
  !define OUTFILE "..\publish\installer\SigxorPreview-Setup-${VERSION}-win-x64.exe"
!endif

!include "MUI2.nsh"

!define APP_NAME "SigxorPreview"
!define APP_DISPLAY_NAME "燧岚预览"
; 旧版英文搜索别名快捷方式，仅用于安装/卸载清理（BRAND-05）
!define APP_SEARCH_ALIAS "Sigxor Quick Look"
!define APP_LEGACY_DISPLAY_NAME "燧岚快速预览"
; 上一次改名的旧标识 SigxorQuickLook，仅用于安装/卸载清理（BRAND-08）
!define APP_PREVIOUS_APP_NAME "SigxorQuickLook"
!define APP_PREVIOUS_EXE "SigxorQuickLook.exe"
!define PREVIOUS_INSTALL_DIR "$LOCALAPPDATA\Programs\${APP_PREVIOUS_APP_NAME}"
!define PREVIOUS_UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_PREVIOUS_APP_NAME}"
; 更早的旧标识 SigXorQuickLook，仅用于安装/卸载清理（BRAND-08）
!define APP_LEGACY_APP_NAME "SigXorQuickLook"
!define APP_LEGACY_SEARCH_ALIAS "SigXor Quick Look"
!define APP_LEGACY_EXE "SigXorQuickLook.exe"
!define LEGACY_INSTALL_DIR "$LOCALAPPDATA\Programs\${APP_LEGACY_APP_NAME}"
!define LEGACY_UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_LEGACY_APP_NAME}"
!define APP_EXE "SigxorPreview.exe"
!define UNINST_EXE "uninstall.exe"
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_NAME}"
!define RUN_KEY "Software\Microsoft\Windows\CurrentVersion\Run"
!define SHORTCUT_DESC "SigxorPreview 燧岚预览：在资源管理器里按空格弹出浮窗快速查看文件"

Name "${APP_DISPLAY_NAME}"
OutFile "${OUTFILE}"
BrandingText "${APP_DISPLAY_NAME} ${VERSION}"
InstallDir "$LOCALAPPDATA\Programs\${APP_NAME}"
InstallDirRegKey HKCU "${UNINST_KEY}" "InstallLocation"
RequestExecutionLevel user
ShowInstDetails nevershow
ShowUninstDetails nevershow

VIProductVersion "${VERSION4}"
VIAddVersionKey "ProductName" "${APP_NAME}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "FileDescription" "${APP_DISPLAY_NAME} 安装程序"
VIAddVersionKey "CompanyName" "燧岚 (FNSoftware)"
VIAddVersionKey "LegalCopyright" "Copyright (c) 2026 pengcunfu"

; ---------- 界面 ----------
!define MUI_ICON "${ICON_FILE}"
!define MUI_UNICON "${ICON_FILE}"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "安装 ${APP_DISPLAY_NAME} ${VERSION}"
!define MUI_WELCOMEPAGE_TEXT "${APP_DISPLAY_NAME}（SigxorPreview）是 Windows 上的文件快速预览工具：在资源管理器或桌面选中文件后按空格即可弹出浮窗快速查看内容。$\r$\n$\r$\n安装到当前用户目录，无需管理员权限；设置、备份与日志保存在「文档\FNSoftware\SigxorPreview」。$\r$\n$\r$\n点击「下一步」继续。"
!define MUI_FINISHPAGE_TITLE "${APP_DISPLAY_NAME} 安装完成"
!define MUI_FINISHPAGE_TEXT "${APP_DISPLAY_NAME} ${VERSION} 已安装到你的电脑。$\r$\n$\r$\n启动后驻留托盘；在资源管理器里选中文件按空格即可快速预览。若系统已安装 DevEnv / Sigxor，首次启动会自动导入原有预览设置。"
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP_EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "立即运行 ${APP_DISPLAY_NAME}"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "SimpChinese"

; ---------- 组件说明 ----------
LangString DESC_SecMain ${LANG_SIMPCHINESE} "主程序、开始菜单快捷方式与卸载程序。"
LangString DESC_SecDesktop ${LANG_SIMPCHINESE} "在桌面创建 ${APP_DISPLAY_NAME} 快捷方式。"
LangString DESC_SecAutostart ${LANG_SIMPCHINESE} "登录 Windows 后自动在托盘静默启动，随时可按空格预览。"

; ---------- 安装段 ----------
Section "主程序" SecMain
  SectionIn RO
  SetShellVarContext current

  nsExec::ExecToLog '"$SYSDIR\taskkill.exe" /IM ${APP_EXE} /F'
  Pop $0
  Sleep 500

  SetOutPath "$INSTDIR"
  File "/oname=${APP_EXE}" "${SRC_EXE}"
  File "/oname=NOTICE" "${SRC_NOTICE}"
  WriteUninstaller "$INSTDIR\${UNINST_EXE}"

  ; 清理旧版本快捷方式（旧显示名与旧名称快捷方式、旧英文搜索别名、旧卸载快捷方式、历史桌面快捷方式）
  Delete "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\${APP_SEARCH_ALIAS}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\${APP_LEGACY_SEARCH_ALIAS}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\${APP_LEGACY_DISPLAY_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\卸载 ${APP_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\卸载 ${APP_DISPLAY_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\卸载 ${APP_LEGACY_DISPLAY_NAME}.lnk"
  RMDir "$SMPROGRAMS\${APP_NAME}"
  Delete "$SMPROGRAMS\${APP_LEGACY_DISPLAY_NAME}\${APP_LEGACY_DISPLAY_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_LEGACY_DISPLAY_NAME}\卸载 ${APP_LEGACY_DISPLAY_NAME}.lnk"
  RMDir "$SMPROGRAMS\${APP_LEGACY_DISPLAY_NAME}"
  Delete "$DESKTOP\${APP_NAME}.lnk"
  Delete "$DESKTOP\${APP_DISPLAY_NAME}.lnk"
  Delete "$DESKTOP\${APP_LEGACY_DISPLAY_NAME}.lnk"

  ; 清理旧标识（SigxorQuickLook）遗留：旧实例、安装目录、开始菜单目录与快捷方式、
  ; 桌面快捷方式、自启值与卸载项（BRAND-08）
  nsExec::ExecToLog '"$SYSDIR\taskkill.exe" /IM ${APP_PREVIOUS_EXE} /F'
  Pop $0
  Sleep 300
  Delete "$DESKTOP\${APP_PREVIOUS_APP_NAME}.lnk"
  Delete "$DESKTOP\${APP_SEARCH_ALIAS}.lnk"
  Delete "$SMPROGRAMS\${APP_PREVIOUS_APP_NAME}\*.lnk"
  RMDir "$SMPROGRAMS\${APP_PREVIOUS_APP_NAME}"
  DeleteRegValue HKCU "${RUN_KEY}" "${APP_PREVIOUS_APP_NAME}"
  DeleteRegKey HKCU "${PREVIOUS_UNINST_KEY}"
  Delete "${PREVIOUS_INSTALL_DIR}\${APP_PREVIOUS_EXE}.bak"
  Delete "${PREVIOUS_INSTALL_DIR}\${APP_PREVIOUS_EXE}.rollback"
  Delete "${PREVIOUS_INSTALL_DIR}\${APP_PREVIOUS_EXE}"
  Delete "${PREVIOUS_INSTALL_DIR}\NOTICE"
  Delete "${PREVIOUS_INSTALL_DIR}\${UNINST_EXE}"
  RMDir "${PREVIOUS_INSTALL_DIR}"

  ; 清理更早的旧标识（SigXorQuickLook）遗留：旧实例、安装目录、开始菜单目录与快捷方式、
  ; 桌面快捷方式、自启值与卸载项（BRAND-08）
  nsExec::ExecToLog '"$SYSDIR\taskkill.exe" /IM ${APP_LEGACY_EXE} /F'
  Pop $0
  Sleep 300
  Delete "$DESKTOP\${APP_LEGACY_APP_NAME}.lnk"
  Delete "$DESKTOP\${APP_LEGACY_SEARCH_ALIAS}.lnk"
  Delete "$SMPROGRAMS\${APP_LEGACY_APP_NAME}\*.lnk"
  RMDir "$SMPROGRAMS\${APP_LEGACY_APP_NAME}"
  DeleteRegValue HKCU "${RUN_KEY}" "${APP_LEGACY_APP_NAME}"
  DeleteRegKey HKCU "${LEGACY_UNINST_KEY}"
  Delete "${LEGACY_INSTALL_DIR}\${APP_LEGACY_EXE}.bak"
  Delete "${LEGACY_INSTALL_DIR}\${APP_LEGACY_EXE}.rollback"
  Delete "${LEGACY_INSTALL_DIR}\${APP_LEGACY_EXE}"
  Delete "${LEGACY_INSTALL_DIR}\NOTICE"
  Delete "${LEGACY_INSTALL_DIR}\${UNINST_EXE}"
  RMDir "${LEGACY_INSTALL_DIR}"

  ; 开始菜单目录统一为 SigxorPreview（无空格）；目录内只放「燧岚预览」一个
  ; 启动快捷方式（开始菜单搜索按可执行文件去重，分建英文别名不会被收录）。
  ; 不创建卸载快捷方式，卸载走 Windows「设置 > 应用」中的卸载项。
  CreateDirectory "$SMPROGRAMS\${APP_NAME}"
  CreateShortcut "$SMPROGRAMS\${APP_NAME}\${APP_DISPLAY_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 SW_SHOWNORMAL "" "${SHORTCUT_DESC}"

  WriteRegStr HKCU "${UNINST_KEY}" "DisplayName" "${APP_DISPLAY_NAME}"
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINST_KEY}" "Publisher" "燧岚 (FNSoftware)"
  WriteRegStr HKCU "${UNINST_KEY}" "Comments" "SigxorPreview 文件快速预览工具"
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayIcon" "$INSTDIR\${APP_EXE}"
  WriteRegStr HKCU "${UNINST_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINST_KEY}" "UninstallString" '"$INSTDIR\${UNINST_EXE}"'
  WriteRegStr HKCU "${UNINST_KEY}" "QuietUninstallString" '"$INSTDIR\${UNINST_EXE}" /S'
  WriteRegDWORD HKCU "${UNINST_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINST_KEY}" "NoRepair" 1
SectionEnd

; /o：桌面快捷方式为可选组件，默认不勾选，安装器不得默认在桌面创建快捷方式
Section /o "桌面快捷方式" SecDesktop
  SetShellVarContext current
  CreateShortcut "$DESKTOP\${APP_DISPLAY_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 SW_SHOWNORMAL "" "${SHORTCUT_DESC}"
SectionEnd

Section /o "开机自动启动" SecAutostart
  WriteRegStr HKCU "${RUN_KEY}" "${APP_NAME}" '"$INSTDIR\${APP_EXE}" --silent'
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecMain} $(DESC_SecMain)
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} $(DESC_SecDesktop)
  !insertmacro MUI_DESCRIPTION_TEXT ${SecAutostart} $(DESC_SecAutostart)
!insertmacro MUI_FUNCTION_DESCRIPTION_END

; ---------- 卸载段 ----------
Section "Uninstall"
  SetShellVarContext current

  nsExec::ExecToLog '"$SYSDIR\taskkill.exe" /IM ${APP_EXE} /F'
  Pop $0
  Sleep 500

  Delete "$INSTDIR\${APP_EXE}.bak"
  Delete "$INSTDIR\${APP_EXE}.rollback"
  Delete "$INSTDIR\.update_ok"
  Delete "$INSTDIR\${APP_EXE}"
  Delete "$INSTDIR\NOTICE"

  Delete "$DESKTOP\${APP_DISPLAY_NAME}.lnk"
  Delete "$DESKTOP\${APP_NAME}.lnk"
  Delete "$DESKTOP\${APP_LEGACY_DISPLAY_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\${APP_DISPLAY_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\${APP_SEARCH_ALIAS}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\${APP_LEGACY_SEARCH_ALIAS}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\${APP_LEGACY_DISPLAY_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\卸载 ${APP_DISPLAY_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\卸载 ${APP_NAME}.lnk"
  RMDir "$SMPROGRAMS\${APP_NAME}"
  Delete "$SMPROGRAMS\${APP_LEGACY_DISPLAY_NAME}\${APP_LEGACY_DISPLAY_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_LEGACY_DISPLAY_NAME}\卸载 ${APP_LEGACY_DISPLAY_NAME}.lnk"
  RMDir "$SMPROGRAMS\${APP_LEGACY_DISPLAY_NAME}"
  Delete "$DESKTOP\${APP_LEGACY_APP_NAME}.lnk"
  Delete "$DESKTOP\${APP_LEGACY_SEARCH_ALIAS}.lnk"
  ; 清理旧标识（SigxorQuickLook）遗留
  nsExec::ExecToLog '"$SYSDIR\taskkill.exe" /IM ${APP_PREVIOUS_EXE} /F'
  Pop $0
  Sleep 300
  Delete "$DESKTOP\${APP_PREVIOUS_APP_NAME}.lnk"
  Delete "$DESKTOP\${APP_SEARCH_ALIAS}.lnk"
  Delete "$SMPROGRAMS\${APP_PREVIOUS_APP_NAME}\*.lnk"
  RMDir "$SMPROGRAMS\${APP_PREVIOUS_APP_NAME}"
  DeleteRegValue HKCU "${RUN_KEY}" "${APP_PREVIOUS_APP_NAME}"
  DeleteRegKey HKCU "${PREVIOUS_UNINST_KEY}"
  Delete "${PREVIOUS_INSTALL_DIR}\${APP_PREVIOUS_EXE}.bak"
  Delete "${PREVIOUS_INSTALL_DIR}\${APP_PREVIOUS_EXE}.rollback"
  Delete "${PREVIOUS_INSTALL_DIR}\${APP_PREVIOUS_EXE}"
  Delete "${PREVIOUS_INSTALL_DIR}\NOTICE"
  Delete "${PREVIOUS_INSTALL_DIR}\${UNINST_EXE}"
  RMDir "${PREVIOUS_INSTALL_DIR}"

  ; 清理更早的旧标识（SigXorQuickLook）遗留
  nsExec::ExecToLog '"$SYSDIR\taskkill.exe" /IM ${APP_LEGACY_EXE} /F'
  Pop $0
  Delete "$SMPROGRAMS\${APP_LEGACY_APP_NAME}\*.lnk"
  RMDir "$SMPROGRAMS\${APP_LEGACY_APP_NAME}"
  DeleteRegValue HKCU "${RUN_KEY}" "${APP_LEGACY_APP_NAME}"
  DeleteRegKey HKCU "${LEGACY_UNINST_KEY}"
  Delete "${LEGACY_INSTALL_DIR}\${APP_LEGACY_EXE}.bak"
  Delete "${LEGACY_INSTALL_DIR}\${APP_LEGACY_EXE}.rollback"
  Delete "${LEGACY_INSTALL_DIR}\${APP_LEGACY_EXE}"
  Delete "${LEGACY_INSTALL_DIR}\NOTICE"
  Delete "${LEGACY_INSTALL_DIR}\${UNINST_EXE}"
  RMDir "${LEGACY_INSTALL_DIR}"

  DeleteRegValue HKCU "${RUN_KEY}" "${APP_NAME}"
  DeleteRegKey HKCU "${UNINST_KEY}"

  Delete "$INSTDIR\${UNINST_EXE}"
  RMDir "$INSTDIR"

  MessageBox MB_YESNO|MB_ICONQUESTION "是否同时删除用户数据（设置、备份、缓存与日志）？$\r$\n$\r$\n位置：$DOCUMENTS\FNSoftware\SigxorPreview$\r$\n选择「否」将保留数据，以后重新安装可继续使用。" /SD IDNO IDNO KeepData
  RMDir /r "$DOCUMENTS\FNSoftware\SigxorPreview"
  KeepData:
SectionEnd
