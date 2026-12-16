; 竹林鸟朱雀 Hub — NSIS 安装程序
; 用便携版 makensis 编译（见 setup\build-nsis.ps1）
; 支持自定义安装目录、开始菜单/桌面快捷方式、驱动与 APO 静默安装、标准卸载项

Unicode true
!include "MUI2.nsh"
!include "FileFunc.nsh"

!define APPNAME   "竹林鸟朱雀 Hub"
!define APPVER    "2.0.11"
!define PUBLISHER "zhulinniao"
!define REGKEY    "Software\ZhubHub"
!define UNKEY     "Software\Microsoft\Windows\CurrentVersion\Uninstall\ZhubHub"

Name "${APPNAME}"
BrandingText "${APPNAME}  ${APPVER}"
OutFile "ZhubHub-Setup.exe"
InstallDir "$PROGRAMFILES64\ZhubHub"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
SetCompressorDictSize 16
CRCCheck on
XPStyle on

VIProductVersion "2.0.11.0"
VIAddVersionKey "ProductName" "${APPNAME}"
VIAddVersionKey "CompanyName" "${PUBLISHER}"
VIAddVersionKey "FileDescription" "${APPNAME} 安装程序"
VIAddVersionKey "FileVersion" "${APPVER}"
VIAddVersionKey "ProductVersion" "${APPVER}"
VIAddVersionKey "LegalCopyright" "非官方重构，与竹林鸟官方无隶属关系"

!define MUI_ICON "zhub.ico"
!define MUI_UNICON "zhub.ico"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\app\bin\ZhubHub.exe"
!define MUI_FINISHPAGE_RUN_TEXT "立即启动 竹林鸟朱雀 Hub"
!define MUI_FINISHPAGE_LINK "项目主页：github.com/qvq9999/zhulinniao-hub"
!define MUI_FINISHPAGE_LINK_LOCATION "https://github.com/qvq9999/zhulinniao-hub"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "SimpChinese"

Var OLD_DIR
Var OLDCAND

; 候选目录存在旧版本主程序才算数，避免被已删除的注册表残留带偏
Function CheckCandidate
  StrCmp $OLD_DIR "" 0 cand_done
  StrCmp $OLDCAND "" cand_done
  IfFileExists "$OLDCAND\app\bin\ZhubHub.exe" 0 cand_done
  StrCpy $OLD_DIR $OLDCAND
  cand_done:
FunctionEnd

; 逐盘查找手动解压/便携版：X:\ZhubHub、X:\Program Files\ZhubHub 等
Function CheckDriveCandidate
  StrCpy $OLDCAND "$9ZhubHub"
  Call CheckCandidate
  StrCpy $OLDCAND "$9Program Files\ZhubHub"
  Call CheckCandidate
  StrCpy $OLDCAND "$9Program Files (x86)\ZhubHub"
  Call CheckCandidate
FunctionEnd

Function .onInit
  ; 如果命令行显式传了 /D= 目录，NSIS 会先把它写进 $INSTDIR；
  ; 与默认目录不同就说明是用户指定，尊重用户选择，不自动覆盖。
  StrCmp $INSTDIR "$PROGRAMFILES64\ZhubHub" 0 init_done

  ; 自动识别旧版本所在目录：注册表（32/64 位视图、HKLM/HKCU 的 InstallDir 与卸载项 InstallLocation）
  ; -> 常见安装位置 -> 各固定盘根目录。找到旧版主程序后默认选中该目录进行覆盖替换。
  StrCpy $OLD_DIR ""
  SetRegView 32
  ReadRegStr $OLDCAND HKLM "Software\ZhubHub" "InstallDir"
  Call CheckCandidate
  ReadRegStr $OLDCAND HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ZhubHub" "InstallLocation"
  Call CheckCandidate
  ReadRegStr $OLDCAND HKCU "Software\ZhubHub" "InstallDir"
  Call CheckCandidate
  ReadRegStr $OLDCAND HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\ZhubHub" "InstallLocation"
  Call CheckCandidate

  SetRegView 64
  ReadRegStr $OLDCAND HKLM "Software\ZhubHub" "InstallDir"
  Call CheckCandidate
  ReadRegStr $OLDCAND HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ZhubHub" "InstallLocation"
  Call CheckCandidate
  ReadRegStr $OLDCAND HKCU "Software\ZhubHub" "InstallDir"
  Call CheckCandidate
  ReadRegStr $OLDCAND HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\ZhubHub" "InstallLocation"
  Call CheckCandidate
  SetRegView 32

  StrCpy $OLDCAND "$PROGRAMFILES64\ZhubHub"
  Call CheckCandidate
  StrCpy $OLDCAND "$PROGRAMFILES\ZhubHub"
  Call CheckCandidate
  StrCpy $OLDCAND "$LOCALAPPDATA\Programs\ZhubHub"
  Call CheckCandidate
  StrCpy $OLDCAND "$LOCALAPPDATA\ZhubHub"
  Call CheckCandidate

  ${GetDrives} "HDD" "CheckDriveCandidate"

  StrCmp $OLD_DIR "" init_done
  StrCpy $INSTDIR $OLD_DIR
  init_done:
FunctionEnd

Section "主程序文件" SEC_APP
  SectionIn RO
  ; 覆盖安装前先关掉正在运行的旧版本
  nsExec::Exec 'taskkill /im ZhubHub.exe /f'

  SetOutPath "$INSTDIR"
  ; 仅覆盖有变化的文件：更新时 ~10MB 驱动不变则跳过重拷，显著加快安装
  SetOverwrite ifdiff
  File /r "stage\*.*"

  WriteRegStr HKLM "${REGKEY}" "InstallDir" "$INSTDIR"
  WriteRegStr HKLM "${REGKEY}" "Version" "${APPVER}"
SectionEnd

Section "音频驱动与音效组件" SEC_DRV
  ; 先检测音效通道是否已绑定：已就绪就跳过驱动安装，避免重启设备打断/静音其它程序的声音
  ; 用主程序原生检测（--repaircheck），不再启动 powershell，显著加快安装
  Delete "$INSTDIR\apo-ready.flag"
  Delete "$INSTDIR\driver-repair.result"
  nsExec::ExecToLog '"$INSTDIR\app\bin\ZhubHub.exe" --repaircheck "$INSTDIR\apo-ready.flag"'
  IfFileExists "$INSTDIR\apo-ready.flag" drv_ready 0
    DetailPrint "首次安装音效组件，设备会短暂重启（约 10~60 秒）…"
    nsExec::ExecToLog '"$INSTDIR\app\bin\ZhubHub.exe" --repair "$INSTDIR\driver" "$INSTDIR\driver-repair.log" "$INSTDIR\driver-repair.result"'
    Goto drv_check
  drv_ready:
    DetailPrint "音效组件已就绪，跳过驱动安装（不重启设备，不影响其它程序声音）"
    Goto drv_done
  drv_check:
    ; 必须确认修复结果，不能让新电脑上的失败被静默吞掉
    ClearErrors
    FileOpen $0 "$INSTDIR\driver-repair.result" r
    IfErrors drv_fail 0
    FileRead $0 $1
    FileClose $0
    Delete "$INSTDIR\driver-repair.result"
    StrCmp $1 "ok" drv_ok drv_fail
  drv_ok:
    DetailPrint "音效组件安装完成"
    Goto drv_done
  drv_fail:
    DetailPrint "音效组件未能自动完成绑定，稍后请在软件内点「修复音效」"
    MessageBox MB_ICONEXCLAMATION "音效组件未能自动完成绑定。$\r$\n请确认耳机已插好后打开「竹林鸟朱雀 Hub」，点击顶栏的「修复音效」；也可以运行开始菜单里的「修复音效（管理员）」。$\r$\n详细日志：$INSTDIR\driver-repair.log"
  drv_done:
  Delete "$INSTDIR\apo-ready.flag"
  Delete "$INSTDIR\driver-repair.result"
SectionEnd

Section "快捷方式" SEC_LNK
  CreateShortCut "$DESKTOP\${APPNAME}.lnk" "$INSTDIR\app\bin\ZhubHub.exe" "" "$INSTDIR\app\bin\ZhubHub.exe" 0
  CreateDirectory "$SMPROGRAMS\${APPNAME}"
  CreateShortCut "$SMPROGRAMS\${APPNAME}\${APPNAME}.lnk" "$INSTDIR\app\bin\ZhubHub.exe" "" "$INSTDIR\app\bin\ZhubHub.exe" 0
  IfFileExists "$INSTDIR\修复音效.cmd" 0 +2
    CreateShortCut "$SMPROGRAMS\${APPNAME}\修复音效（管理员）.lnk" "$INSTDIR\修复音效.cmd" "" "$INSTDIR\app\bin\ZhubHub.exe" 0
  CreateShortCut "$SMPROGRAMS\${APPNAME}\卸载 ${APPNAME}.lnk" "$INSTDIR\Uninstall.exe"
SectionEnd

Section "卸载信息" SEC_REG
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  WriteRegStr HKLM "${UNKEY}" "DisplayName" "${APPNAME}"
  WriteRegStr HKLM "${UNKEY}" "DisplayVersion" "${APPVER}"
  WriteRegStr HKLM "${UNKEY}" "Publisher" "${PUBLISHER}"
  WriteRegStr HKLM "${UNKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNKEY}" "DisplayIcon" "$INSTDIR\app\bin\ZhubHub.exe,0"
  WriteRegStr HKLM "${UNKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKLM "${UNKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKLM "${UNKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNKEY}" "NoRepair" 1

  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKLM "${UNKEY}" "EstimatedSize" "$0"
SectionEnd

Section "Uninstall"
  nsExec::Exec 'taskkill /im ZhubHub.exe /f'
  Sleep 300

  Delete "$DESKTOP\${APPNAME}.lnk"
  RMDir /r "$SMPROGRAMS\${APPNAME}"

  DeleteRegKey HKLM "${UNKEY}"
  DeleteRegKey HKLM "${REGKEY}"

  RMDir /r "$INSTDIR\app"
  RMDir /r "$INSTDIR\driver"
  Delete "$INSTDIR\修复音效.cmd"
  Delete "$INSTDIR\一键修复音效.cmd"
  Delete "$INSTDIR\repair-apo.ps1"
  Delete "$INSTDIR\driver-repair.log"
  Delete "$INSTDIR\driver-repair.result"
  Delete "$INSTDIR\apo-ready.flag"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"

  ; 保留 %APPDATA%\ZhubHub 里的设置与 EQ 曲线；驱动留在系统中，可在设备管理器卸载
SectionEnd
