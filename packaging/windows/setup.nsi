; The server edition's Windows setup. Built on Linux by packaging/build-server-packages.sh, which
; defines VERSION, VERSION_NUMBERS, APP, DELETE_FILES, ICON and OUTPUT.
;
; Without a window: setup.exe /S [/SERVICE=1|0] [/PATH=1|0]
;   What is not named stays as it is, or for a first installation: on the PATH, no service.
; To remove it:    uninstall.exe /S [/DELETESETTINGS]
; Exit codes: 0 done, 1 canceled, 2 something else went wrong, 3 the program is in use, 4 installed,
; but the service did not start.

Unicode true
Target amd64-unicode
SetCompressor /SOLID lzma
RequestExecutionLevel admin
ManifestDPIAware true

!include MUI2.nsh
!include LogicLib.nsh
!include FileFunc.nsh
!include Sections.nsh

!define NAME "OpenAudible Book Organizer Server"
!define SERVICE "BookOrganizer"
!define PAGE "http://127.0.0.1:5123/"
!define PROGRAM "book-organizer.exe"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\BookOrganizerServer"
!define MENU "$SMPROGRAMS\Book Organizer Server"
; The settings and history of the service, in the ProgramData folder.
!define DATA "$APPDATA\Book Organizer"

Name "${NAME}"
Caption "${NAME} ${VERSION}"
BrandingText "${NAME} ${VERSION}"
OutFile "${OUTPUT}"
; There is no page to choose another folder on. Anyone can write to a folder made in most other
; places, and a program that starts with the computer must not be theirs to replace.
InstallDir "$PROGRAMFILES64\Book Organizer Server"

VIProductVersion "${VERSION_NUMBERS}"
VIAddVersionKey ProductName "${NAME}"
VIAddVersionKey ProductVersion "${VERSION}"
VIAddVersionKey FileDescription "${NAME} setup"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey LegalCopyright "GPL-3.0-only"

!define MUI_ICON "${ICON}"
!define MUI_UNICON "${ICON}"
; The logo of electron-ui/build/icon.png on its own green, 164 by 314.
!define MUI_WELCOMEFINISHPAGE_BITMAP "${__FILEDIR__}/wizard.bmp"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TEXT "This installs the server edition: a web page and the command $\"book-organizer$\". It can run in the background and sort new audiobooks on its own.$\r$\n$\r$\nLooking for an app with a window of its own? That is the desktop edition, a separate download.$\r$\n$\r$\nYour audiobooks are not touched by installing, updating or removing it."
!define MUI_COMPONENTSPAGE_SMALLDESC
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Open the web page"
!define MUI_FINISHPAGE_RUN_FUNCTION OpenPage
!define MUI_FINISHPAGE_SHOWREADME "$INSTDIR\README.txt"
!define MUI_FINISHPAGE_SHOWREADME_TEXT "Show how to let it reach your audiobooks"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!define MUI_PAGE_CUSTOMFUNCTION_SHOW HidePageWithoutService
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_COMPONENTS
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE English

Var PreviousFolder ; where it is installed already, or empty
Var PreviousPath   ; the folder an earlier setup put on the PATH, or empty
Var HadService     ; 1 when the service is there already
Var Updating       ; 1 in an uninstaller run by a newer setup, which only takes the files away

; ── Shared by the setup and the uninstaller ──────────────────────────────────

!macro SharedFunctions un

; Leaves 1 on the stack when the service exists, 0 otherwise.
Function ${un}ServiceExists
  nsExec::Exec '"$SYSDIR\sc.exe" query ${SERVICE}'
  Pop $0
  ${If} $0 == 0
    Push 1
  ${Else}
    Push 0
  ${EndIf}
FunctionEnd

; Stops the service and returns once nothing runs the program in the folder on the stack any more.
; Ends the setup when it stays in use, before a single file is changed.
Function ${un}StopProgram
  Pop $R0
  nsExec::Exec '"$SYSDIR\sc.exe" stop ${SERVICE}'
  Pop $0
  ; Finishing what it was doing can take the service a moment.
  StrCpy $R1 2
  ${If} $0 == 0
    StrCpy $R1 60
    DetailPrint "Waiting for the service to stop"
  ${EndIf}

  ${Do}
    ${IfNot} ${FileExists} "$R0\${PROGRAM}"
      Return
    ${EndIf}
    ; Windows refuses to open a running program for writing.
    ClearErrors
    FileOpen $0 "$R0\${PROGRAM}" a
    ${IfNot} ${Errors}
      FileClose $0
      Return
    ${EndIf}

    ${If} $R1 > 0
      IntOp $R1 $R1 - 1
      Sleep 500
    ${ElseIf} ${Cmd} `MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "The Book Organizer is running. Close the window it runs in, then try again." /SD IDCANCEL IDCANCEL`
      SetErrorLevel 3
      Quit
    ${EndIf}
  ${Loop}
FunctionEnd

; Changes the PATH of everybody on this computer. The action ("add" or "remove") and the folder are
; on the stack. PowerShell does it because a string here holds 1,023 characters and a PATH is often
; longer: writing back a cut one would break other programs.
Function ${un}ChangePath
  Pop $R0
  Pop $R1
  InitPluginsDir
  File "/oname=$PLUGINSDIR\path.ps1" "${__FILEDIR__}/path.ps1"
  nsExec::ExecToLog '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$PLUGINSDIR\path.ps1" $R1 "$R0"'
  Pop $0
  ${If} $0 == 0
    ; So that windows opened from now on see it without signing in again.
    SendMessage ${HWND_BROADCAST} ${WM_SETTINGCHANGE} 0 "STR:Environment" /TIMEOUT=5000
  ${Else}
    DetailPrint "The PATH could not be changed."
  ${EndIf}
FunctionEnd

!macroend

!insertmacro SharedFunctions ""
!insertmacro SharedFunctions "un."

; ── Setup ────────────────────────────────────────────────────────────────────

Section "Program" SectionProgram
  SectionIn RO

  ${If} $PreviousFolder != ""
    Push $PreviousFolder
    Call StopProgram
    ; The version being replaced removes its own files, which it knows by name. "_?=" keeps it from
    ; copying itself elsewhere and coming back before it is done, hence the copy made here.
    InitPluginsDir
    CopyFiles /SILENT "$PreviousFolder\uninstall.exe" "$PLUGINSDIR\previous.exe"
    ExecWait '"$PLUGINSDIR\previous.exe" /S /UPDATE _?=$PreviousFolder' $0
    ${If} $0 != 0
      MessageBox MB_OK|MB_ICONSTOP "The version already installed could not be replaced (code $0)." /SD IDOK
      SetErrorLevel 2
      Quit
    ${EndIf}
  ${Else}
    Push $INSTDIR
    Call StopProgram
  ${EndIf}

  SetOutPath "$INSTDIR"
  ClearErrors
  File /r "${APP}/*.*"
  WriteUninstaller "$INSTDIR\uninstall.exe"
  ${If} ${Errors}
    MessageBox MB_OK|MB_ICONSTOP "The files could not be written to $INSTDIR." /SD IDOK
    SetErrorLevel 2
    Quit
  ${EndIf}

  WriteRegStr HKLM "${UNINSTALL_KEY}" DisplayName "${NAME}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" DisplayVersion "${VERSION}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" DisplayIcon "$INSTDIR\uninstall.exe"
  WriteRegStr HKLM "${UNINSTALL_KEY}" Publisher "orbitalteapot"
  WriteRegStr HKLM "${UNINSTALL_KEY}" URLInfoAbout "https://github.com/orbitalteapot/OpenAudible-BookOrganizer"
  WriteRegStr HKLM "${UNINSTALL_KEY}" InstallLocation "$INSTDIR"
  WriteRegStr HKLM "${UNINSTALL_KEY}" UninstallString '"$INSTDIR\uninstall.exe"'
  WriteRegStr HKLM "${UNINSTALL_KEY}" QuietUninstallString '"$INSTDIR\uninstall.exe" /S'
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" NoModify 1
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" NoRepair 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" EstimatedSize $0
SectionEnd

Section "$\"book-organizer$\" in every command prompt" SectionPath
SectionEnd

Section /o "Run in the background, starting with Windows" SectionService
SectionEnd

; What the two choices above mean, whether they were just made or unmade.
Section "-Apply"
  ${If} $PreviousPath != ""
  ${AndIf} $PreviousPath != $INSTDIR
    Push remove
    Push $PreviousPath
    Call ChangePath
    StrCpy $PreviousPath ""
  ${EndIf}
  ${If} ${SectionIsSelected} ${SectionPath}
    Push add
    Push $INSTDIR
    Call ChangePath
    WriteRegStr HKLM "${UNINSTALL_KEY}" PathFolder "$INSTDIR"
  ${ElseIf} $PreviousPath != ""
    Push remove
    Push $PreviousPath
    Call ChangePath
    DeleteRegValue HKLM "${UNINSTALL_KEY}" PathFolder
  ${EndIf}

  CreateDirectory "${MENU}"
  CreateShortcut "${MENU}\Read me.lnk" "$INSTDIR\README.txt"
  Delete "${MENU}\Open Book Organizer.url"
  Delete "${MENU}\Start Book Organizer.lnk"
  ${If} ${SectionIsSelected} ${SectionService}
    WriteINIStr "${MENU}\Open Book Organizer.url" InternetShortcut URL "${PAGE}"
    Call SetUpService
  ${Else}
    ; "pause" keeps the window open when it could not start, so that the reason can be read.
    CreateShortcut "${MENU}\Start Book Organizer.lnk" "$SYSDIR\cmd.exe" \
      '/c ""$INSTDIR\${PROGRAM}" serve --data "%LOCALAPPDATA%\Book Organizer Server" || pause"' "$INSTDIR\uninstall.exe"
    ${If} $HadService == 1
      nsExec::ExecToLog '"$SYSDIR\sc.exe" delete ${SERVICE}'
      Pop $0
    ${EndIf}
  ${EndIf}
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SectionProgram} "The web page and the command line, in Program Files."
  !insertmacro MUI_DESCRIPTION_TEXT ${SectionPath} "Adds it to the PATH, so that you can type book-organizer in any folder."
  !insertmacro MUI_DESCRIPTION_TEXT ${SectionService} "A Windows service with an account of its own. Only this computer can open its web page."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

Function .onInit
  SetRegView 64
  SetShellVarContext all

  ReadRegStr $PreviousFolder HKLM "${UNINSTALL_KEY}" InstallLocation
  ReadRegStr $PreviousPath HKLM "${UNINSTALL_KEY}" PathFolder
  ${IfNot} ${FileExists} "$PreviousFolder\uninstall.exe"
    StrCpy $PreviousFolder ""
  ${EndIf}

  Call ServiceExists
  Pop $HadService
  ${If} $HadService == 1
    !insertmacro SelectSection ${SectionService}
  ${EndIf}
  ${If} $PreviousFolder != ""
  ${AndIf} $PreviousPath == ""
    !insertmacro UnselectSection ${SectionPath}
  ${EndIf}

  ${GetParameters} $R0
  ${GetOptions} $R0 "/SERVICE=" $R1
  ${If} $R1 == 1
    !insertmacro SelectSection ${SectionService}
  ${ElseIf} $R1 == 0
    !insertmacro UnselectSection ${SectionService}
  ${EndIf}
  ${GetOptions} $R0 "/PATH=" $R1
  ${If} $R1 == 1
    !insertmacro SelectSection ${SectionPath}
  ${ElseIf} $R1 == 0
    !insertmacro UnselectSection ${SectionPath}
  ${EndIf}
FunctionEnd

Function SetUpService
  StrCpy $R2 '\"$INSTDIR\${PROGRAM}\" serve --data \"${DATA}\"'
  ${If} $HadService == 1
    ; Only where the program is. The account may have been changed since, to reach a network drive.
    nsExec::ExecToLog '"$SYSDIR\sc.exe" config ${SERVICE} binPath= "$R2"'
    Pop $0
  ${Else}
    ; An account Windows makes for this service alone, with no more rights than an ordinary user.
    nsExec::ExecToLog '"$SYSDIR\sc.exe" create ${SERVICE} binPath= "$R2" start= delayed-auto obj= "NT SERVICE\${SERVICE}" DisplayName= "OpenAudible Book Organizer"'
    Pop $0
    nsExec::ExecToLog '"$SYSDIR\sc.exe" description ${SERVICE} "Sorts an OpenAudible library into Author / Series / Book folders. Web page: ${PAGE}"'
    Pop $1
    nsExec::ExecToLog '"$SYSDIR\sc.exe" failure ${SERVICE} reset= 86400 actions= restart/5000/restart/60000/restart/300000'
    Pop $1

    ; Others on this computer can make folders in ProgramData, so this one starts out with a fresh
    ; owner and permissions: Windows itself, administrators and the service.
    CreateDirectory "${DATA}"
    nsExec::ExecToLog '"$SYSDIR\icacls.exe" "${DATA}" /setowner *S-1-5-32-544 /q'
    Pop $1
    nsExec::ExecToLog '"$SYSDIR\icacls.exe" "${DATA}" /reset /q'
    Pop $1
    nsExec::ExecToLog '"$SYSDIR\icacls.exe" "${DATA}" /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" "NT SERVICE\${SERVICE}:(OI)(CI)M" /q'
    Pop $1
    ${If} $1 != 0
      DetailPrint "The permissions of ${DATA} could not be set; settings may not be saved."
    ${EndIf}
  ${EndIf}

  ; Two organizers cannot have the same port, and the page would open the one that was there first. Only
  ; looked at the first time: a service that has been here before may have been given another port.
  ${If} $0 == 0
  ${AndIf} $HadService != 1
    nsExec::Exec '"$INSTDIR\${PROGRAM}" health --url ${PAGE}'
    Pop $1
    ${If} $1 == 0
      MessageBox MB_OK|MB_ICONEXCLAMATION "The Book Organizer is installed, but its service was not started: another one already answers at ${PAGE}. Stop that one, then start $\"OpenAudible Book Organizer$\" in Services." /SD IDOK
      SetErrorLevel 4
      Return
    ${EndIf}
  ${EndIf}

  ${If} $0 == 0
    nsExec::ExecToLog '"$SYSDIR\sc.exe" start ${SERVICE}'
    Pop $0
  ${EndIf}
  ; Windows calls it started before it has tried to open its port.
  ${If} $0 == 0
  ${AndIf} $HadService != 1
    StrCpy $R1 30
    ${Do}
      Sleep 500
      nsExec::Exec '"$INSTDIR\${PROGRAM}" health --url ${PAGE}'
      Pop $0
      ${If} $0 == 0
        ${ExitDo}
      ${EndIf}
      IntOp $R1 $R1 - 1
    ${LoopUntil} $R1 == 0
  ${EndIf}
  ${If} $0 != 0
    MessageBox MB_OK|MB_ICONEXCLAMATION "The Book Organizer is installed, but its service did not start (code $0). Does another program already use port 5123? The Windows Event Viewer may say more." /SD IDOK
    SetErrorLevel 4
  ${EndIf}
FunctionEnd

; The last page offers to open the web page, which only answers when the service runs.
Function HidePageWithoutService
  ${IfNot} ${SectionIsSelected} ${SectionService}
    SendMessage $mui.FinishPage.Run ${BM_SETCHECK} ${BST_UNCHECKED} 0
    ShowWindow $mui.FinishPage.Run ${SW_HIDE}
  ${EndIf}
FunctionEnd

; Through Explorer, so that the browser runs as the person at the computer and not as administrator.
Function OpenPage
  Exec '"$WINDIR\explorer.exe" "${PAGE}"'
FunctionEnd

; ── Uninstaller ──────────────────────────────────────────────────────────────

Section "un.Program" UninstallProgram
  SectionIn RO

  Push $INSTDIR
  Call un.StopProgram
  !include "${DELETE_FILES}"
  Delete "$INSTDIR\uninstall.exe"

  ${If} $Updating != 1
    Call un.ServiceExists
    Pop $0
    ${If} $0 == 1
      nsExec::ExecToLog '"$SYSDIR\sc.exe" delete ${SERVICE}'
      Pop $0
    ${EndIf}

    ReadRegStr $PreviousPath HKLM "${UNINSTALL_KEY}" PathFolder
    ${If} $PreviousPath != ""
      Push remove
      Push $PreviousPath
      Call un.ChangePath
    ${EndIf}

    Delete "${MENU}\Read me.lnk"
    Delete "${MENU}\Open Book Organizer.url"
    Delete "${MENU}\Start Book Organizer.lnk"
    RMDir "${MENU}"
    DeleteRegKey HKLM "${UNINSTALL_KEY}"
    RMDir "$INSTDIR"
  ${EndIf}
SectionEnd

Section /o "un.Settings and history" UninstallSettings
  ; By name: whatever else somebody keeps in that folder is theirs.
  Delete "${DATA}\settings.json*"
  Delete "${DATA}\history.json*"
  RMDir "${DATA}"
SectionEnd

!insertmacro MUI_UNFUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${UninstallProgram} "The program and its service. Your audiobooks are not touched."
  !insertmacro MUI_DESCRIPTION_TEXT ${UninstallSettings} "What you chose on the page, and the history of earlier sorts. Leave them if you may install it again."
!insertmacro MUI_UNFUNCTION_DESCRIPTION_END

Function un.onInit
  SetRegView 64
  SetShellVarContext all

  ${GetParameters} $R0
  ClearErrors
  ${GetOptions} $R0 "/UPDATE" $R1
  ${IfNot} ${Errors}
    StrCpy $Updating 1
  ${EndIf}
  ClearErrors
  ${GetOptions} $R0 "/DELETESETTINGS" $R1
  ${IfNot} ${Errors}
    !insertmacro SelectSection ${UninstallSettings}
  ${EndIf}
FunctionEnd
