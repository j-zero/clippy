; Installs Clippy for the current Windows user, without administrator rights.
; Usage: makensis -DVERSION=1.2.3 -DAPP=folder -DOUT=setup.exe setup.nsi     Silent: setup.exe /S
Unicode true
!ifdef FAST ; for tests, the setup becomes larger
    SetCompressor zlib
!else
    SetCompressor /SOLID lzma
!endif
RequestExecutionLevel user
!include MUI2.nsh
!include LogicLib.nsh

!define UNINSTALL "Software\Microsoft\Windows\CurrentVersion\Uninstall\Clippy"
Name "Clippy"
OutFile "${OUT}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey ProductName "Clippy"
VIAddVersionKey FileDescription "Clippy Setup"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey LegalCopyright "MIT, j-zero"

!define MUI_ICON "..\org.clippy.App.ico"
!define MUI_UNICON "..\org.clippy.App.ico"
!define MUI_FINISHPAGE_RUN "$INSTDIR\clippy.exe"
!insertmacro MUI_PAGE_LICENSE "..\..\LICENSE"
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "German"

; The folder is fixed, because it is replaced and removed as a whole.
Function .onInit
    StrCpy $INSTDIR "$LOCALAPPDATA\Programs\Clippy"
FunctionEnd

!macro WaitUntilClosed
    StrCpy $1 0
    ${While} ${FileExists} "$INSTDIR\clippy.exe"
        ClearErrors
        FileOpen $0 "$INSTDIR\clippy.exe" a ; fails while the program is running
        ${IfNot} ${Errors}
            FileClose $0
            ${ExitWhile}
        ${EndIf}
        IntOp $1 $1 + 1
        ${If} $1 > 20
            StrCpy $1 0
            MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Clippy läuft noch. Bitte über das Symbol im Infobereich beenden." /SD IDCANCEL IDRETRY +3
            SetErrorLevel 2
            Quit
        ${EndIf}
        Sleep 500
    ${EndWhile}
!macroend

Section
    !insertmacro WaitUntilClosed
    RMDir /r "$INSTDIR.new"
    SetOutPath "$INSTDIR.new"
    ClearErrors
    File /r "${APP}\*"
    WriteUninstaller "$INSTDIR.new\uninstall.exe"
    FileOpen $0 "$INSTDIR.new\.self-update" w
    FileClose $0
    ; Never replace a working version by one that does not even start.
    StrCpy $0 1
    ${IfNot} ${Errors}
        ExecWait '"$INSTDIR.new\clippy.exe" --version' $0
    ${EndIf}
    SetOutPath "$PROFILE" ; a folder in use cannot be renamed
    ${If} $0 != 0
        RMDir /r "$INSTDIR.new"
        MessageBox MB_ICONSTOP "Die neue Version startet auf diesem System nicht. Es wurde nichts geändert." /SD IDOK
        SetErrorLevel 1
        Quit
    ${EndIf}
    ${If} ${FileExists} "$INSTDIR\*.*"
        RMDir /r "$INSTDIR.old"
        ClearErrors
        Rename "$INSTDIR" "$INSTDIR.old"
        ${If} ${Errors}
            RMDir /r "$INSTDIR.new"
            MessageBox MB_ICONSTOP "Der Programmordner wird noch verwendet. Es wurde nichts geändert." /SD IDOK
            SetErrorLevel 1
            Quit
        ${EndIf}
    ${EndIf}
    ClearErrors
    Rename "$INSTDIR.new" "$INSTDIR"
    ${If} ${Errors}
        Rename "$INSTDIR.old" "$INSTDIR"
        MessageBox MB_ICONSTOP "Die Installation ist fehlgeschlagen." /SD IDOK
        SetErrorLevel 1
        Quit
    ${EndIf}

    CreateShortcut "$SMPROGRAMS\Clippy.lnk" "$INSTDIR\clippy.exe"
    WriteRegStr HKCU "${UNINSTALL}" "DisplayName" "Clippy"
    WriteRegStr HKCU "${UNINSTALL}" "DisplayVersion" "${VERSION}"
    WriteRegStr HKCU "${UNINSTALL}" "DisplayIcon" "$INSTDIR\clippy.exe"
    WriteRegStr HKCU "${UNINSTALL}" "Publisher" "j-zero"
    WriteRegStr HKCU "${UNINSTALL}" "UninstallString" '"$INSTDIR\uninstall.exe"'
    WriteRegStr HKCU "${UNINSTALL}" "QuietUninstallString" '"$INSTDIR\uninstall.exe" /S'
    WriteRegDWORD HKCU "${UNINSTALL}" "NoModify" 1
    WriteRegDWORD HKCU "${UNINSTALL}" "NoRepair" 1
SectionEnd

; Settings and screenshots stay.
Section "Uninstall"
    StrCpy $INSTDIR "$LOCALAPPDATA\Programs\Clippy"
    !insertmacro WaitUntilClosed
    SetOutPath "$PROFILE"
    RMDir /r "$INSTDIR"
    RMDir /r "$INSTDIR.old"
    RMDir /r "$INSTDIR.failed"
    Delete "$SMPROGRAMS\Clippy.lnk"
    DeleteRegKey HKCU "${UNINSTALL}"
    DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "Clippy"
SectionEnd
