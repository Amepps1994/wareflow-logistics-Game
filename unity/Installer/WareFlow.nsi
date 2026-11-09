; WareFlow's Windows installer for the Unity game: the player build (unity/Build/WareFlow) packed into
; WareFlow-Setup-<version>.exe. Build it with build-installer.ps1 beside this file, which lists the player's files and
; runs makensis; nothing else needs to define anything.
;
; It installs as the original desktop app's installer did (electron-builder.yml's nsis section and
; desktop/installer.nsh):
;  - for the current Windows user only, so it never asks for administrator approval;
;  - into %LOCALAPPDATA%\Programs\WareFlow, or the folder an earlier WareFlow was installed in, and the player may pick
;    another (a folder whose path does not name WareFlow gets a WareFlow folder inside it, as electron-builder's did);
;  - Start menu and desktop shortcuts named WareFlow (--no-desktop-shortcut leaves the desktop one out);
;  - an uninstaller, "Uninstall WareFlow.exe", listed in Settings > Apps as "WareFlow <version>" by WareFlow, under the
;    original's registry key (electron-builder's GUID for the app id io.github.amepps1994.wareflow), so this version
;    replaces an installed WareFlow 1.x (the Electron game) or an earlier 2.x in place: their own uninstaller runs
;    first, quietly, as electron-builder's installer ran the previous one;
;  - a running WareFlow is asked to close first (it saves as it quits), with the original's wording;
;  - saves are never touched: the Unity game's are under %USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow (pinned
;    there by Game/DataFolder.cs whatever the company name becomes), the original's under %APPDATA%\WareFlow, and
;    uninstalling removes only the files this installer put in.
; /S installs silently and /D=<folder> picks the folder; --updated skips the folder page and, with /S, --force-run
; opens the game afterwards (what an updater passes).
;
; From build-installer.ps1: VERSION (2.0.0), VERSION_WIN (2.0.0.0), FILE_LIST (the generated list of the player's
; files: the macros WareFlowInstallFiles and WareFlowRemoveFiles, made from the script's fixed list of what a player
; build holds, so a stray file in the build folder is never installed), OUT_FILE and ICON.

Unicode true
ManifestDPIAware true
SetCompressor /SOLID lzma
RequestExecutionLevel user

!macro Needs NAME
  !ifndef ${NAME}
    !error "${NAME} is not defined: build the installer with build-installer.ps1."
  !endif
!macroend
!insertmacro Needs VERSION
!insertmacro Needs VERSION_WIN
!insertmacro Needs FILE_LIST
!insertmacro Needs OUT_FILE
!insertmacro Needs ICON

!define PRODUCT_NAME "WareFlow"
; the publisher shown in Settings > Apps and the file properties; the saves folder does not follow it (Game/DataFolder.cs)
!define COMPANY_NAME "WareFlow"
!define DESCRIPTION "WareFlow: Logistics Command — an isometric warehouse logistics management game."
!define APP_GUID "5183b3b4-b7d1-5a06-8c75-44cee4bc7076"
!define INSTALL_KEY "Software\${APP_GUID}"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_GUID}"
!define APP_EXE "WareFlow.exe"
!define UNINSTALL_EXE "Uninstall WareFlow.exe"
!define SHORTCUT_NAME "WareFlow"
; the game's window title, and the mutex it holds while it runs (Game/WindowState.cs, Game/SingleInstance.cs)
!define WINDOW_TITLE "WareFlow: Logistics Command"
!define GAME_MUTEX "Local\WareFlow.Game"
!define /date YEAR "%Y"

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "WinMessages.nsh"
!include "${FILE_LIST}"

Name "${PRODUCT_NAME}"
OutFile "${OUT_FILE}"
BrandingText "${PRODUCT_NAME} ${VERSION}"
InstallDir "$LOCALAPPDATA\Programs\${PRODUCT_NAME}"
InstallDirRegKey HKCU "${INSTALL_KEY}" InstallLocation
ShowInstDetails nevershow
ShowUninstDetails nevershow

!define MUI_ICON "${ICON}"
!define MUI_UNICON "${ICON}"

; the WareFlow installed before this one, if any: its version, folder and uninstaller
Var oldVersion
Var oldDir
Var oldUninstaller

!define MUI_PAGE_CUSTOMFUNCTION_PRE SkipIfUpdated
!insertmacro MUI_PAGE_DIRECTORY
!define MUI_PAGE_CUSTOMFUNCTION_PRE InstFilesPre
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_FUNCTION StartGame
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_WELCOME
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH

!insertmacro MUI_LANGUAGE "English"

VIProductVersion "${VERSION_WIN}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "ProductName" "${PRODUCT_NAME}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "CompanyName" "${COMPANY_NAME}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "LegalCopyright" "Copyright © ${YEAR} ${COMPANY_NAME}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "FileDescription" "${DESCRIPTION}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "FileVersion" "${VERSION}"

; ------------------------------------------------------------------ a running WareFlow

; Ask each window of a class and title to close (the game saves as it quits).
!macro CloseWindowsOf CLASS TITLE
  StrCpy $1 0
  ${Do}
    FindWindow $1 "${CLASS}" "${TITLE}" "" $1
    ${If} $1 = 0
      ${Break}
    ${EndIf}
    System::Call 'user32::PostMessageW(p r1, i ${WM_CLOSE}, p 0, p 0)'
  ${Loop}
!macroend

!macro RunningGameFunctions UN
  ; $0 = 1 while a WareFlow runs: the Unity game (its mutex or its window) or the original 1.x (its window). Uses $1.
  Function ${UN}GameRunning
    StrCpy $0 0
    System::Call 'kernel32::OpenMutexW(i 0x00100000, i 0, w "${GAME_MUTEX}") p .r1'
    ${If} $1 <> 0
      System::Call 'kernel32::CloseHandle(p r1)'
      StrCpy $0 1
      Return
    ${EndIf}
    FindWindow $1 "UnityWndClass" "${WINDOW_TITLE}"
    ${If} $1 <> 0
      StrCpy $0 1
      Return
    ${EndIf}
    FindWindow $1 "Chrome_WidgetWin_1" "${WINDOW_TITLE}"
    ${If} $1 <> 0
      StrCpy $0 1
    ${EndIf}
  FunctionEnd

  ; A running WareFlow is asked to close, as electron-builder's installer asked (its words): it saves and quits, and
  ; the installer waits for it; one that will not close is left to the player, or the install stops.
  Function ${UN}CloseRunningGame
    again:
    Call ${UN}GameRunning
    ${If} $0 = 0
      Return
    ${EndIf}
    MessageBox MB_OKCANCEL|MB_ICONEXCLAMATION "${PRODUCT_NAME} is running.$\nClick OK to close it.$\nIf it doesn't close, try closing it manually." /SD IDOK IDOK close
    SetErrorLevel 2
    Quit
    close:
    DetailPrint "Closing running ${PRODUCT_NAME}..."
    !insertmacro CloseWindowsOf "UnityWndClass" "${WINDOW_TITLE}"
    !insertmacro CloseWindowsOf "UnityWndClass" "${PRODUCT_NAME}"
    !insertmacro CloseWindowsOf "Chrome_WidgetWin_1" "${WINDOW_TITLE}"
    ; up to 20 s for it to save and quit
    StrCpy $2 0
    ${Do}
      Sleep 500
      Call ${UN}GameRunning
      ${If} $0 = 0
        Return
      ${EndIf}
      IntOp $2 $2 + 1
    ${LoopUntil} $2 >= 40
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "${PRODUCT_NAME} cannot be closed. $\nPlease close it manually and click Retry to continue." /SD IDCANCEL IDRETRY again
    SetErrorLevel 2
    Quit
  FunctionEnd
!macroend
!insertmacro RunningGameFunctions ""
!insertmacro RunningGameFunctions "un."

; ------------------------------------------------------------------ the installer

Function .onInit
  ; one installer at a time: a second one brings the first forward
  System::Call 'kernel32::CreateMutexW(p 0, i 1, w "${APP_GUID}") p .r1 ?e'
  Pop $0
  ${If} $0 = 183
    StrCpy $1 0
    ${Do}
      FindWindow $1 "#32770" "" "" $1
      ${If} $1 = 0
        ${Break}
      ${EndIf}
      System::Call 'user32::GetWindowTextW(p r1, w .r2, i ${NSIS_MAX_STRLEN})'
      ${If} $2 == "$(^SetupCaption)"
        SendMessage $1 ${WM_SYSCOMMAND} 0xF120 0 /TIMEOUT=2000
        System::Call 'user32::SetForegroundWindow(p r1)'
        ${Break}
      ${EndIf}
    ${Loop}
    Abort
  ${EndIf}

  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONEXCLAMATION "64-bit Windows is required" /SD IDOK
    SetErrorLevel 2
    Quit
  ${EndIf}
  ${IfNot} ${AtLeastWin10}
    MessageBox MB_OK|MB_ICONEXCLAMATION "Windows 10 or later is required" /SD IDOK
    SetErrorLevel 2
    Quit
  ${EndIf}
  SetRegView 64
  SetShellVarContext current

  Call FindOldVersion
  ; WareFlow 1.x, the Electron game: its careers stay where they are, but this version reads them only from a file
  ${If} $oldDir != ""
  ${AndIf} ${FileExists} "$oldDir\resources\app.asar"
    MessageBox MB_OKCANCEL|MB_ICONINFORMATION "WareFlow $oldVersion is installed in $oldDir, and WareFlow ${VERSION} replaces it.$\r$\n$\r$\nYour careers from WareFlow $oldVersion stay on this computer, but WareFlow ${VERSION} opens them only from an exported file. To carry one on, open WareFlow $oldVersion first, press Export on its saved game on the title screen, then use Import a save in WareFlow ${VERSION}.$\r$\n$\r$\nClick OK to install WareFlow ${VERSION} now, or Cancel to export your careers first." /SD IDOK IDOK replace
    Quit
    replace:
  ${EndIf}
FunctionEnd

; The WareFlow installed before (1.x or 2.x share the key): its version, its uninstaller (the quoted part of its
; UninstallString) and its folder.
Function FindOldVersion
  ReadRegStr $oldVersion HKCU "${UNINSTALL_KEY}" DisplayVersion
  ReadRegStr $R0 HKCU "${UNINSTALL_KEY}" UninstallString
  StrCpy $oldUninstaller ""
  StrCpy $R1 $R0 1
  ${If} $R1 == '"'
    StrCpy $R2 1
    ${Do}
      StrCpy $R1 $R0 1 $R2
      ${If} $R1 == '"'
      ${OrIf} $R1 == ""
        ${Break}
      ${EndIf}
      IntOp $R2 $R2 + 1
    ${Loop}
    IntOp $R2 $R2 - 1
    StrCpy $oldUninstaller $R0 $R2 1
  ${Else}
    StrCpy $oldUninstaller $R0
  ${EndIf}
  ReadRegStr $oldDir HKCU "${INSTALL_KEY}" InstallLocation
  ${If} $oldDir == ""
  ${AndIf} $oldUninstaller != ""
    ${GetParent} $oldUninstaller $oldDir
  ${EndIf}
FunctionEnd

; The folder page is not shown to an update (--updated): it goes where the game already is.
Function SkipIfUpdated
  ${GetParameters} $R0
  ClearErrors
  ${GetOptions} $R0 "--updated" $R1
  ${IfNot} ${Errors}
    Abort
  ${EndIf}
FunctionEnd

Function InstFilesPre
  Call EnsureFolder
FunctionEnd

; The game goes in a folder of its own: one whose path names WareFlow (as electron-builder's installer made sure), so
; it never lands loose in a folder such as Games or Downloads.
Function EnsureFolder
  StrCpy $R6 "$INSTDIR" 1 -1
  ${If} $R6 == "\"
    StrCpy $INSTDIR "$INSTDIR" -1
  ${EndIf}
  StrLen $R1 "${PRODUCT_NAME}"
  StrLen $R2 "$INSTDIR"
  IntOp $R4 $R2 - $R1
  ${For} $R3 0 $R4
    StrCpy $R5 "$INSTDIR" $R1 $R3
    ${If} $R5 == "${PRODUCT_NAME}"
      Return
    ${EndIf}
  ${Next}
  StrCpy $INSTDIR "$INSTDIR\${PRODUCT_NAME}"
FunctionEnd

; The earlier WareFlow's own uninstaller, quietly, keeping its data (its saves), as electron-builder's installer ran
; the previous version's: a copy of it from the temporary folder, so it can remove its whole folder.
Function RemoveOldVersion
  ${If} $oldUninstaller == ""
    Return
  ${EndIf}
  ${IfNot} ${FileExists} "$oldUninstaller"
    Return
  ${EndIf}
  DetailPrint "Removing ${PRODUCT_NAME} $oldVersion..."
  InitPluginsDir
  CopyFiles /SILENT "$oldUninstaller" "$PLUGINSDIR\old-uninstaller.exe"
  StrCpy $R5 0
  ${Do}
    IntOp $R5 $R5 + 1
    ClearErrors
    ExecWait '"$PLUGINSDIR\old-uninstaller.exe" /S /KEEP_APP_DATA /currentuser --updated _?=$oldDir' $R0
    ${If} ${Errors}
      ; it could not be run from there (a policy, say): from where it is
      ClearErrors
      ExecWait '"$oldUninstaller" /S /KEEP_APP_DATA /currentuser --updated _?=$oldDir' $R0
    ${EndIf}
    ${If} ${Errors}
      DetailPrint "The uninstaller of ${PRODUCT_NAME} $oldVersion could not be run; its files are replaced instead."
      Return
    ${EndIf}
    ${If} $R0 = 0
      Return
    ${EndIf}
    Sleep 1000
  ${LoopUntil} $R5 >= 3
  MessageBox MB_OK|MB_ICONEXCLAMATION "Failed to uninstall old application files. Please try running the installer again. (Error $R0)" /SD IDOK
  SetErrorLevel 2
  Quit
FunctionEnd

Function StartGame
  SetOutPath "$INSTDIR"
  Exec '"$INSTDIR\${APP_EXE}"'
FunctionEnd

Section "Install"
  SetShellVarContext current
  Call EnsureFolder
  Call CloseRunningGame
  Call RemoveOldVersion

  SetOutPath "$INSTDIR"
  !insertmacro WareFlowInstallFiles
  WriteUninstaller "$INSTDIR\${UNINSTALL_EXE}"

  ; where the next installer finds this one, and Settings > Apps
  WriteRegStr HKCU "${INSTALL_KEY}" InstallLocation "$INSTDIR"
  WriteRegStr HKCU "${INSTALL_KEY}" ShortcutName "${SHORTCUT_NAME}"
  DeleteRegValue HKCU "${INSTALL_KEY}" KeepShortcuts
  WriteRegStr HKCU "${UNINSTALL_KEY}" DisplayName "${PRODUCT_NAME} ${VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" UninstallString '"$INSTDIR\${UNINSTALL_EXE}" /currentuser'
  WriteRegStr HKCU "${UNINSTALL_KEY}" QuietUninstallString '"$INSTDIR\${UNINSTALL_EXE}" /currentuser /S'
  WriteRegStr HKCU "${UNINSTALL_KEY}" DisplayVersion "${VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" DisplayIcon "$INSTDIR\${APP_EXE},0"
  WriteRegStr HKCU "${UNINSTALL_KEY}" Publisher "${COMPANY_NAME}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" Comments "${DESCRIPTION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" InstallLocation "$INSTDIR"
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" NoModify 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" NoRepair 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" EstimatedSize "$0"

  ; the shortcuts (their working folder is the game's)
  CreateShortCut "$SMPROGRAMS\${SHORTCUT_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 "" "" "${DESCRIPTION}"
  ${GetParameters} $R0
  ClearErrors
  ${GetOptions} $R0 "--no-desktop-shortcut" $R1
  ${If} ${Errors}
    CreateShortCut "$DESKTOP\${SHORTCUT_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 "" "" "${DESCRIPTION}"
  ${EndIf}
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'

  ; an update started silently with --force-run opens the game once installed (the finish page offers it otherwise)
  ClearErrors
  ${GetOptions} $R0 "--force-run" $R1
  ${IfNot} ${Errors}
  ${AndIf} ${Silent}
    Call StartGame
  ${EndIf}
SectionEnd

; ------------------------------------------------------------------ the uninstaller

Function un.onInit
  SetRegView 64
  SetShellVarContext current
FunctionEnd

; Only what the installer put in goes (the list is this version's), then the folder if nothing else is in it. The
; saves are elsewhere and stay.
Section "Uninstall"
  SetShellVarContext current
  Call un.CloseRunningGame
  !insertmacro WareFlowRemoveFiles
  Delete "$INSTDIR\${UNINSTALL_EXE}"
  RMDir "$INSTDIR"

  ReadRegStr $R0 HKCU "${INSTALL_KEY}" ShortcutName
  ${If} $R0 == ""
    StrCpy $R0 "${SHORTCUT_NAME}"
  ${EndIf}
  Delete "$DESKTOP\$R0.lnk"
  Delete "$SMPROGRAMS\$R0.lnk"
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'

  DeleteRegKey HKCU "${UNINSTALL_KEY}"
  DeleteRegKey HKCU "${INSTALL_KEY}"
SectionEnd
