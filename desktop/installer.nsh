; Added to the NSIS installer by electron-builder (installer.nsh in buildResources).
; WareFlow installs for the current Windows user only, so the "who is this for" page
; is skipped: an install for all users would ask for administrator approval at every
; update, and a standard account could never update it. Saves are per user either way.
!macro customInstallMode
  StrCpy $isForceCurrentInstall "1"
!macroend
