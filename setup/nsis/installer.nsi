; 竹林鸟朱雀 Hub — NSIS 安装程序
; 用便携版 makensis 编译（见 setup\build-nsis.ps1）
; 支持自定义安装目录、开始菜单/桌面快捷方式、驱动与 APO 静默安装、标准卸载项

Unicode true
!include "MUI2.nsh"
!include "FileFunc.nsh"

!define APPNAME   "竹林鸟朱雀 Hub"
!define APPVER    "1.7.0"
!define PUBLISHER "zhulinniao"
!define REGKEY    "Software\ZhubHub"
!define UNKEY     "Software\Microsoft\Windows\CurrentVersion\Uninstall\ZhubHub"

Name "${APPNAME}"
BrandingText "${APPNAME}  ${APPVER}"
OutFile "ZhubHub-Setup.exe"
InstallDir "$PROGRAMFILES64\ZhubHub"
InstallDirRegKey HKLM "${REGKEY}" "InstallDir"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
SetCompressorDictSize 64
CRCCheck on
XPStyle on

VIProductVersion "1.7.0.0"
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

Section "主程序文件" SEC_APP
  SectionIn RO
  ; 覆盖安装前先关掉正在运行的旧版本
  nsExec::Exec 'taskkill /im ZhubHub.exe /f'

  SetOutPath "$INSTDIR"
  SetOverwrite on
  File /r "stage\*.*"

  WriteRegStr HKLM "${REGKEY}" "InstallDir" "$INSTDIR"
  WriteRegStr HKLM "${REGKEY}" "Version" "${APPVER}"
SectionEnd

Section "音频驱动与音效组件" SEC_DRV
  DetailPrint "安装音频驱动，设备会短暂重启（约 10~60 秒）…"

  nsExec::ExecToLog 'pnputil /add-driver "$INSTDIR\driver\base\CM002X1.Inf" /install'
  nsExec::ExecToLog 'pnputil /add-driver "$INSTDIR\driver\apo\CM002X1_APO.inf" /install'
  nsExec::ExecToLog 'pnputil /add-driver "$INSTDIR\driver\ext\CM002X1_Ext.inf" /install'
  nsExec::ExecToLog 'pnputil /add-driver "$INSTDIR\driver\base\CM002X1.Inf" /install'
  nsExec::ExecToLog 'pnputil /add-driver "$INSTDIR\driver\ext\CM002X1_Ext.inf" /install'

  DetailPrint "重启耳机设备…"
  nsExec::ExecToLog 'pnputil /restart-device /deviceid "USB\VID_0D8C&PID_0334&MI_00"'
  Sleep 2500

  DetailPrint "检查音效组件注册…"
  ReadRegStr $0 HKLM "SYSTEM\CurrentControlSet\Control\Class\{5989fce8-9cd0-467d-8a6a-5419e31529d4}\0000\AudioEngine\AudioProcessingObjects\{22677C05-5EC6-443C-8082-8D4A1662F4A3}" "FriendlyName"
  StrCmp $0 "" 0 drv_ok
    DetailPrint "未读到 APO 注册信息，尝试修复（可能需要几十秒）…"
    nsExec::ExecToLog 'powershell -NoProfile -ExecutionPolicy Bypass -File "$INSTDIR\repair-apo.ps1" -Drv "$INSTDIR\driver" -LogPath "$INSTDIR\driver-repair.log"'
  drv_ok:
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
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"

  ; 保留 %APPDATA%\ZhubHub 里的设置与 EQ 曲线；驱动留在系统中，可在设备管理器卸载
SectionEnd
