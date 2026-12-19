Unicode true
!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"

!ifndef ROOT
!define ROOT ".."
!endif
!ifndef APP_VERSION
!define APP_VERSION "0.1.6"
!endif

!define APP_NAME "GlassLink"
!define APP_PUBLISHER "GlassLink"
!define APP_EXE "GlassLink.App.exe"
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassLink"

!define COL_TITLE 0x22150B
!define COL_BODY 0x53453A
!define COL_MUTED 0x87776B

Name "${APP_NAME} ${APP_VERSION}"
OutFile "${ROOT}\dist\GlassLinkSetup-${APP_VERSION}.exe"
InstallDir "$LOCALAPPDATA\Programs\GlassLink"
InstallDirRegKey HKCU "Software\GlassLink" "InstallDir"
RequestExecutionLevel user
SetCompressor /SOLID lzma
SetCompressorDictSize 64

VIProductVersion "${APP_VERSION}.0"
VIAddVersionKey "ProductName" "${APP_NAME}"
VIAddVersionKey "ProductVersion" "${APP_VERSION}"
VIAddVersionKey "FileVersion" "${APP_VERSION}.0"
VIAddVersionKey "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey "FileDescription" "GlassLink Installer"
VIAddVersionKey "LegalCopyright" "GlassLink"

!define MUI_ICON "${ROOT}\src\windows\GlassLink.App\Assets\app.ico"
!define MUI_UNICON "${ROOT}\src\windows\GlassLink.App\Assets\app.ico"
!define MUI_ABORTWARNING
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_BITMAP "${ROOT}\installer\header.bmp"
!define MUI_DIRECTORYPAGE_TEXT_TOP "点「浏览…」可以换到 D 盘等其他位置。"

Page custom onWelcome
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
Page custom onFinish onFinishLeave

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

Var hFontTitle
Var hFontBody
Var hFontMuted
Var hCtlRun

Function onWelcome
    !insertmacro MUI_HEADER_TEXT "欢迎使用 GlassLink ${APP_VERSION}" ""

    nsDialogs::Create 1018
    Pop $0
    ${If} $0 == error
        Abort
    ${EndIf}

    CreateFont $hFontTitle "Microsoft YaHei UI" "15" "600"
    CreateFont $hFontBody "Microsoft YaHei UI" "9" "400"
    CreateFont $hFontMuted "Microsoft YaHei UI" "8" "400"

    ${NSD_CreateLabel} 0 2 100% 22u "让手机与电脑连成一块屏"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $hFontTitle 1
    SetCtlColors $0 ${COL_TITLE} transparent

    ${NSD_CreateLabel} 0 34 100% 14u "GlassLink 支持手机投屏到电脑，也支持手机或笔记本充当副屏。"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $hFontBody 1
    SetCtlColors $0 ${COL_BODY} transparent

    ${NSD_CreateLabel} 0 56 100% 14u "仅当前用户安装，无需管理员权限，位置可自选。"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $hFontBody 1
    SetCtlColors $0 ${COL_BODY} transparent

    ${NSD_CreateLabel} 0 72 100% 14u "副屏功能需先安装 Parsec 虚拟显示器。"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $hFontBody 1
    SetCtlColors $0 ${COL_BODY} transparent

    ${NSD_CreateLabel} 0 88 100% 14u "仅在同一局域网内工作，画面不经过任何服务器。"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $hFontBody 1
    SetCtlColors $0 ${COL_BODY} transparent

    ${NSD_CreateLabel} 0 114 100% 12u "点击「安装」开始。"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $hFontMuted 1
    SetCtlColors $0 ${COL_MUTED} transparent

    GetDlgItem $0 $HWNDPARENT 1
    SendMessage $0 ${WM_SETTEXT} 0 "STR:安装(&I)"

    nsDialogs::Show
FunctionEnd

Function onFinish
    !insertmacro MUI_HEADER_TEXT "安装完成" ""

    GetDlgItem $0 $HWNDPARENT 3
    EnableWindow $0 0
    GetDlgItem $0 $HWNDPARENT 2
    ShowWindow $0 ${SW_HIDE}

    nsDialogs::Create 1018
    Pop $0
    ${If} $0 == error
        Abort
    ${EndIf}

    CreateFont $hFontTitle "Microsoft YaHei UI" "15" "600"
    CreateFont $hFontBody "Microsoft YaHei UI" "9" "400"
    CreateFont $hFontMuted "Microsoft YaHei UI" "8" "400"

    ${NSD_CreateLabel} 0 2 100% 22u "GlassLink 已就绪"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $hFontTitle 1
    SetCtlColors $0 ${COL_TITLE} transparent

    ${NSD_CreateLabel} 0 34 100% 14u "副屏功能需要已安装 Parsec 虚拟显示器。"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $hFontBody 1
    SetCtlColors $0 ${COL_BODY} transparent

    ${NSD_CreateLabel} 0 50 100% 14u "首次连接时，请在防火墙提示中允许局域网访问。"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $hFontBody 1
    SetCtlColors $0 ${COL_BODY} transparent

    ${NSD_CreateCheckbox} 0 74 100% 12u "立即启动 GlassLink"
    Pop $hCtlRun
    SendMessage $hCtlRun ${WM_SETFONT} $hFontBody 1
    SendMessage $hCtlRun ${BM_SETCHECK} ${BST_CHECKED} 0

    ${NSD_CreateLabel} 0 100 100% 12u "可随时在「设置 → 应用」中卸载，不影响已保存的配对记录。"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $hFontMuted 1
    SetCtlColors $0 ${COL_MUTED} transparent

    ${NSD_CreateLabel} 0 116 100% 12u "安装位置：$INSTDIR"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $hFontMuted 1
    SetCtlColors $0 ${COL_MUTED} transparent

    GetDlgItem $0 $HWNDPARENT 1
    SendMessage $0 ${WM_SETTEXT} 0 "STR:完成(&F)"

    nsDialogs::Show
FunctionEnd

Function onFinishLeave
    SendMessage $hCtlRun ${BM_GETCHECK} 0 0 $0
    ${If} $0 == ${BST_CHECKED}
        Exec '"$INSTDIR\${APP_EXE}"'
    ${EndIf}
FunctionEnd

Section "GlassLink" SEC_MAIN
    SetShellVarContext current

    ClearErrors
    CreateDirectory "$INSTDIR"
    ClearErrors
    FileOpen $0 "$INSTDIR\.glasslink-write-probe" w
    ${If} ${Errors}
        ${IfNot} ${Silent}
            MessageBox MB_OK|MB_ICONSTOP "无法写入：$\r$\n$INSTDIR$\r$\n$\r$\n请重新运行安装程序，选择一个当前用户有写权限的文件夹（例如「文档」，或 D 盘上自建的文件夹）。C:\Program Files 需要管理员权限。"
        ${EndIf}
        SetErrorLevel 2
        Abort
    ${EndIf}
    FileClose $0
    Delete "$INSTDIR\.glasslink-write-probe"

    SetOutPath "$INSTDIR"
    File /r "${ROOT}\dist\win-x64\*.*"

    WriteUninstaller "$INSTDIR\Uninstall.exe"

    CreateDirectory "$SMPROGRAMS\GlassLink"
    CreateShortcut "$SMPROGRAMS\GlassLink\GlassLink.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0
    CreateShortcut "$DESKTOP\GlassLink.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0

    WriteRegStr HKCU "Software\GlassLink" "InstallDir" "$INSTDIR"
    WriteRegStr HKCU "${UNINST_KEY}" "DisplayName" "${APP_NAME}"
    WriteRegStr HKCU "${UNINST_KEY}" "DisplayVersion" "${APP_VERSION}"
    WriteRegStr HKCU "${UNINST_KEY}" "Publisher" "${APP_PUBLISHER}"
    WriteRegStr HKCU "${UNINST_KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNINST_KEY}" "DisplayIcon" "$INSTDIR\${APP_EXE}"
    WriteRegStr HKCU "${UNINST_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegStr HKCU "${UNINST_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
    WriteRegDWORD HKCU "${UNINST_KEY}" "NoModify" 1
    WriteRegDWORD HKCU "${UNINST_KEY}" "NoRepair" 1
    WriteRegDWORD HKCU "${UNINST_KEY}" "EstimatedSize" 350000
SectionEnd

Section "Uninstall"
    SetShellVarContext current

    ClearErrors
    Delete "$INSTDIR\${APP_EXE}"
    ${If} ${Errors}
        ${IfNot} ${Silent}
            MessageBox MB_OK|MB_ICONEXCLAMATION "GlassLink 正在运行，请先退出程序，再重新卸载。"
        ${EndIf}
        SetErrorLevel 2
        Abort
    ${EndIf}

    Delete "$DESKTOP\GlassLink.lnk"
    Delete "$SMPROGRAMS\GlassLink\GlassLink.lnk"
    RMDir "$SMPROGRAMS\GlassLink"

    RMDir /r "$INSTDIR"

    DeleteRegKey HKCU "Software\GlassLink"
    DeleteRegKey HKCU "${UNINST_KEY}"
SectionEnd
