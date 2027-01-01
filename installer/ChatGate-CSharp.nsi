; ChatGate 1.0 — installer for the C# app (src/ChatGate).
; Build first: dotnet publish src/ChatGate -c Release -o dist\app
; Then:         makensis installer/ChatGate-CSharp.nsi
; Output is dist\ChatGate_Setup.exe so the in-app updater keeps resolving the same asset.

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "WinVer.nsh"

!define APP_NAME       "ChatGate"
!ifndef APP_VERSION
  !define APP_VERSION  "1.0.0"
!endif
!define APP_PUBLISHER  "twhippp"
!define APP_EXE        "ChatGate.exe"
!define APP_URL        "https://github.com/twhippp/ChatGate"
!define UNINSTALL_KEY  "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_NAME}"
; The WebView2 Evergreen Runtime, as registered in the 32-bit view either
; machine-wide or per user.
!define WEBVIEW2_CLIENT "SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
!define WEBVIEW2_LINK  "https://go.microsoft.com/fwlink/p/?LinkId=2124703"

!ifndef APP_VERSION4
  !define APP_VERSION4 "1.0.0.0"
!endif

; A fresh clone has no dist\, and makensis does not create the output folder.
!system "if not exist ..\dist mkdir ..\dist"

Name              "${APP_NAME} ${APP_VERSION}"
OutFile           "..\dist\ChatGate_Setup.exe"
Unicode           True
RequestExecutionLevel user

InstallDir        "$LOCALAPPDATA\${APP_NAME}"
InstallDirRegKey  HKCU "${UNINSTALL_KEY}" "InstallLocation"

VIProductVersion "${APP_VERSION4}"
VIAddVersionKey "ProductName"     "${APP_NAME}"
VIAddVersionKey "FileDescription" "${APP_NAME} installer"
VIAddVersionKey "FileVersion"     "${APP_VERSION}"
VIAddVersionKey "ProductVersion"  "${APP_VERSION}"
VIAddVersionKey "CompanyName"     "${APP_PUBLISHER}"
VIAddVersionKey "LegalCopyright"  "(c) ${APP_PUBLISHER}"

!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN       "$INSTDIR\${APP_EXE}"
!define MUI_FINISHPAGE_RUN_TEXT  "Launch ${APP_NAME} now"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Function .onInit
    ; The composition control needs Windows 10 2004 (build 19041): an older Windows
    ; would install and then never show the overlay.
    ${IfNot} ${AtLeastWin10}
        MessageBox MB_ICONSTOP "ChatGate needs Windows 10 version 2004 or newer."
        Abort
    ${EndIf}

    SetRegView 64
    ReadRegStr $0 HKLM "SOFTWARE\Microsoft\Windows NT\CurrentVersion" "CurrentBuildNumber"
    SetRegView lastused
    IntCmp $0 19041 build_ok old_build build_ok

    old_build:
    MessageBox MB_ICONSTOP "ChatGate needs Windows 10 version 2004 (build 19041) or newer."
    Abort

    build_ok:
    ; Upgrade: 0.4.1-beta and 1.0 both install into %LOCALAPPDATA%\ChatGate, and a
    ; running copy cannot be replaced.
    nsExec::Exec 'taskkill /IM ${APP_EXE} /F'
    Pop $0
FunctionEnd

Section "ChatGate" SecMain
    SetOutPath "$INSTDIR"
    ; A publish folder, not a build folder: the exe is self-contained and the
    ; Python folder holds the private TikTok runtime (Python, TikTokLive and
    ; tiktok_chat.py) built by build-tiktok-runtime.ps1. Symbols and XML docs
    ; are build output, not something an install needs.
    File /r /x "*.pdb" /x "*.xml" "..\dist\app\*.*"

    ; 0.4.1-beta installed these next to its exe and registered its OBS script;
    ; 1.0 keeps the icon and badges under Resources, so an upgrade would leave
    ; the old copies (and the stale OBS launcher) behind.
    Delete "$INSTDIR\ChatGate.ico"
    RMDir /r "$INSTDIR\badges"
    Delete "$APPDATA\obs-studio\scripts\obs-chatgate-launcher.lua"
    Delete "$PROGRAMFILES32\Steam\steamapps\common\OBS Studio\data\obs-plugins\frontend-tools\scripts\obs-chatgate-launcher.lua"
    Delete "$PROGRAMFILES32\OBS Studio\data\obs-plugins\frontend-tools\scripts\obs-chatgate-launcher.lua"
    Delete "$PROGRAMFILES64\OBS Studio\data\obs-plugins\frontend-tools\scripts\obs-chatgate-launcher.lua"

    WriteUninstaller "$INSTDIR\Uninstall.exe"

    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName"     "${APP_NAME}"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion"  "${APP_VERSION}"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher"       "${APP_PUBLISHER}"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon"     "$INSTDIR\${APP_EXE}"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegStr HKCU "${UNINSTALL_KEY}" "URLInfoAbout"    "${APP_URL}"

    CreateShortcut "$SMPROGRAMS\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}"
    CreateShortcut "$DESKTOP\${APP_NAME}.lnk"    "$INSTDIR\${APP_EXE}"
SectionEnd

; WebView2 is a system runtime, so it is checked after the files land: a missing
; runtime is a clear message with the download link, never a silent no-op window.
Section "WebView2 Runtime" SecWebView2
    ; The runtime registers under WOW6432Node, and it can be installed per user.
    SetRegView 32
    ReadRegStr $0 HKLM "${WEBVIEW2_CLIENT}" "pv"
    ReadRegStr $1 HKCU "${WEBVIEW2_CLIENT}" "pv"
    SetRegView lastused

    ${If} $0 == ""
    ${AndIf} $1 == ""
        MessageBox MB_YESNO|MB_ICONQUESTION \
            "ChatGate needs the Microsoft Edge WebView2 Runtime, which is not installed.$\r$\n$\r$\nOpen the download page now?" \
            IDNO done
        ExecShell "open" "${WEBVIEW2_LINK}"
    ${EndIf}
    done:
SectionEnd

Section "Uninstall"
    nsExec::Exec 'taskkill /IM ${APP_EXE} /F'
    Pop $0

    Delete "$SMPROGRAMS\${APP_NAME}.lnk"
    Delete "$DESKTOP\${APP_NAME}.lnk"
    RMDir /r "$INSTDIR"
    DeleteRegKey HKCU "${UNINSTALL_KEY}"

    ; %APPDATA%\ChatGate (settings and chatgate.json) is left in place on purpose:
    ; reinstalling keeps the streamer's settings.
SectionEnd
