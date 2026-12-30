; Installateur d'Unpark (NSIS 3, compilé sous Linux par build.sh : makensis).
; Paramètres passés par build.sh : -DVERSION=X.Y.Z -DEXE=<exe publié> -DOUTFILE=<installateur à produire>
;
; Assistant : Bienvenue → dossier (C:\Program Files\Unpark) → options (raccourci bureau, lancer à la fin) → installation → terminé.
; Désinstalleur : « Remettre les réglages Windows comme avant Unpark ? » (Unpark.exe --tout-annuler), puis question séparée
; sur les données (%AppData%\Unpark, et la sauvegarde « Tout annuler » dans C:\ProgramData\Unpark\sauvegardes\SID du compte connecté,
; supprimée par Unpark.exe --supprimer-sauvegarde), puis suppression de l'appli, des raccourcis et de l'entrée « Applications installées ».
; Uniquement ce que contient le paquet NSIS d'Ubuntu (MUI2, nsDialogs, FileFunc, LogicLib) : aucun module tiers.

Unicode True
ManifestDPIAware True
RequestExecutionLevel admin
SetCompressor /SOLID lzma

; Signature Authenticode du désinstalleur (compilation GitHub Actions, voir .github/workflows/build.yml) :
; le désinstalleur est fabriqué par makensis lui-même, il faut donc le sortir, le faire signer, puis le remettre.
; 1er passage : -DUNINSTALLER_OUT=<fichier> y copie le désinstalleur produit (non signé), pour l'envoyer à la signature.
; 2e passage : -DSIGNED_UNINSTALLER=<fichier> le remplace par sa version signée, seulement si c'est exactement le même
; fichier plus une signature (scripts/authenticode-same.py) ; sinon la compilation s'arrête.
; Sans ces options (build.sh sur le serveur), rien ne change.
!ifdef UNINSTALLER_OUT
  !uninstfinalize 'cp "%1" "${UNINSTALLER_OUT}"' = 0
!endif
!ifdef SIGNED_UNINSTALLER
  ; makensis travaille dans le dossier installer/ : chemin relatif à ce dossier (comme ../LICENSE).
  !uninstfinalize 'python3 -I "../scripts/authenticode-same.py" "%1" "${SIGNED_UNINSTALLER}" --copy' = 0
!endif

!ifndef VERSION
  !error "VERSION manquante (build.sh passe -DVERSION=X.Y.Z)"
!endif
!ifndef EXE
  !error "EXE manquant (build.sh passe -DEXE=chemin de Unpark.exe)"
!endif
!ifndef OUTFILE
  !define OUTFILE "Unpark-Setup-v${VERSION}.exe"
!endif

!define APP "Unpark"
!define PUBLISHER "Unpark"
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Unpark"
!define SITE "https://unpark.fr"
!define DISCORD "https://discord.unpark.fr"

Name "${APP}"
OutFile "${OUTFILE}"
InstallDir "$PROGRAMFILES64\Unpark"
; Réinstallation : le dossier déjà choisi est repris dans .onInit (InstallDirRegKey lirait la vue 32 bits du registre).
BrandingText "Unpark v${VERSION}"
ShowInstDetails show
ShowUninstDetails show

; Propriétés de l'installateur (clic droit → Propriétés → Détails).
VIProductVersion "${VERSION}.0"
VIFileVersion "${VERSION}.0"
VIAddVersionKey /LANG=1036 "ProductName" "${APP}"
VIAddVersionKey /LANG=1036 "CompanyName" "${PUBLISHER}"
VIAddVersionKey /LANG=1036 "FileDescription" "Installation d'Unpark"
VIAddVersionKey /LANG=1036 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1036 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1036 "LegalCopyright" "${PUBLISHER}"

!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "x64.nsh"

; ---------- Apparence : logo Unpark partout ----------
!define MUI_ICON "../src/Unpark/Assets/Unpark.ico"
!define MUI_UNICON "../src/Unpark/Assets/Unpark.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "welcome.bmp"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "welcome.bmp"
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_RIGHT
!define MUI_HEADERIMAGE_BITMAP "header.bmp"
!define MUI_HEADERIMAGE_UNBITMAP "header.bmp"
!define MUI_ABORTWARNING
!define MUI_ABORTWARNING_TEXT "Arrêter l'installation d'Unpark ?"

; ---------- Pages de l'installateur ----------
!define MUI_WELCOMEPAGE_TITLE "Bienvenue dans l'installation d'Unpark"
!define MUI_WELCOMEPAGE_TEXT "Unpark v${VERSION} : ton PC bien réglé, rien d'autre (Windows 10 et 11).$\r$\n$\r$\nRien n'est modifié sur ton PC pendant l'installation : les réglages se choisissent ensuite dans l'appli, et tout s'annule avec « Tout annuler ».$\r$\n$\r$\nUne version d'Unpark est déjà installée ? Elle sera mise à jour, en gardant tes réglages.$\r$\n$\r$\nClique sur Suivant pour continuer."
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
Page custom OptionsPage OptionsLeave
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "Unpark est installé"
!define MUI_FINISHPAGE_TEXT "Unpark v${VERSION} est installé.$\r$\n$\r$\nTu le retrouves dans le menu Démarrer (clic droit → « Épingler à la barre des tâches » pour l'avoir sous la main).$\r$\n$\r$\nClique sur Terminer pour fermer l'assistant."
!insertmacro MUI_PAGE_FINISH

; ---------- Pages du désinstalleur ----------
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "French"

; ---------- Options (raccourci bureau, lancer à la fin) ----------
Var Dialog
Var DesktopBox
Var LaunchBox
Var WantDesktop
Var WantLaunch

Function .onInit
  ; Registre et dossiers en vue 64 bits : même clé que celle lue par l'appli (WindowsRegistry, vue 64 bits).
  SetRegView 64
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "Unpark fonctionne seulement sur Windows 64 bits."
    Abort
  ${EndIf}
  ; Réinstallation par-dessus : même dossier que l'installation existante (sauf dossier imposé avec /D=).
  ReadRegStr $0 HKLM "${UNINST_KEY}" "InstallLocation"
  ${If} $0 != ""
  ${AndIf} $INSTDIR == "$PROGRAMFILES64\Unpark"
    StrCpy $INSTDIR $0
  ${EndIf}
  StrCpy $WantDesktop ${BST_CHECKED}
  StrCpy $WantLaunch ${BST_CHECKED}
  ; Installation silencieuse (/S) : raccourci bureau oui, lancement non.
  ${If} ${Silent}
    StrCpy $WantLaunch ${BST_UNCHECKED}
  ${EndIf}
FunctionEnd

Function OptionsPage
  !insertmacro MUI_HEADER_TEXT "Options" "Choisis les raccourcis et ce qui se passe à la fin de l'installation."
  nsDialogs::Create 1018
  Pop $Dialog
  ${If} $Dialog == error
    Abort
  ${EndIf}
  ${NSD_CreateLabel} 0 0 100% 24u "Unpark sera aussi ajouté au menu Démarrer."
  Pop $0
  ${NSD_CreateCheckbox} 0 32u 100% 12u "Créer un raccourci sur le bureau"
  Pop $DesktopBox
  ${NSD_SetState} $DesktopBox $WantDesktop
  ${NSD_CreateCheckbox} 0 52u 100% 12u "Lancer Unpark à la fin"
  Pop $LaunchBox
  ${NSD_SetState} $LaunchBox $WantLaunch
  nsDialogs::Show
FunctionEnd

Function OptionsLeave
  ${NSD_GetState} $DesktopBox $WantDesktop
  ${NSD_GetState} $LaunchBox $WantLaunch
FunctionEnd

; Unpark ouvert (exe verrouillé) : on demande de le fermer plutôt que d'écraser à moitié.
!macro WaitUnparkClosed un
Function ${un}WaitUnparkClosed
  ${DoWhile} ${FileExists} "$INSTDIR\Unpark.exe"
    ClearErrors
    FileOpen $0 "$INSTDIR\Unpark.exe" a
    ${IfNot} ${Errors}
      FileClose $0
      ${Break}
    ${EndIf}
    ${If} ${Silent}
      Sleep 1000
    ${Else}
      MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Unpark est ouvert.$\r$\n$\r$\nFerme-le (icône près de l'horloge : clic droit → Quitter Unpark), puis clique sur Réessayer." IDRETRY retry
      Abort "Annulé : Unpark est encore ouvert."
      retry:
    ${EndIf}
  ${Loop}
FunctionEnd
!macroend
!insertmacro WaitUnparkClosed ""
!insertmacro WaitUnparkClosed "un."

; ---------- Installation ----------
Section "Unpark" SecMain
  SectionIn RO
  Call WaitUnparkClosed

  SetOutPath "$INSTDIR"
  ; Même exe que la version portable, sous un nom fixe : chemin stable pour le menu Démarrer et l'épinglage.
  File "/oname=Unpark.exe" "${EXE}"
  ; Licence GPL-3.0, livrée avec l'appli.
  File "/oname=LICENSE.txt" "..\LICENSE"
  ; Restes d'une mise à jour automatique (ancienne version renommée en .old, téléchargement abandonné en .new).
  Delete "$INSTDIR\Unpark.exe.old"
  Delete "$INSTDIR\Unpark.exe.new"
  WriteUninstaller "$INSTDIR\uninstall.exe"

  ; Raccourcis pour tous les utilisateurs.
  SetShellVarContext all
  CreateShortcut "$SMPROGRAMS\Unpark.lnk" "$INSTDIR\Unpark.exe" "" "$INSTDIR\Unpark.exe" 0 SW_SHOWNORMAL "" "Ton PC bien réglé"
  ${If} $WantDesktop == ${BST_CHECKED}
    CreateShortcut "$DESKTOP\Unpark.lnk" "$INSTDIR\Unpark.exe" "" "$INSTDIR\Unpark.exe" 0 SW_SHOWNORMAL "" "Ton PC bien réglé"
  ${Else}
    Delete "$DESKTOP\Unpark.lnk"
  ${EndIf}

  ; Entrée « Paramètres → Applications installées » (une seule clé : réinstaller la met à jour, sans doublon).
  WriteRegStr HKLM "${UNINST_KEY}" "DisplayName" "${APP}"
  WriteRegStr HKLM "${UNINST_KEY}" "DisplayIcon" "$INSTDIR\Unpark.exe,0"
  WriteRegStr HKLM "${UNINST_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINST_KEY}" "Publisher" "${PUBLISHER}"
  WriteRegStr HKLM "${UNINST_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINST_KEY}" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegStr HKLM "${UNINST_KEY}" "QuietUninstallString" '"$INSTDIR\uninstall.exe" /S'
  WriteRegStr HKLM "${UNINST_KEY}" "URLInfoAbout" "${SITE}"
  WriteRegStr HKLM "${UNINST_KEY}" "HelpLink" "${DISCORD}"
  WriteRegDWORD HKLM "${UNINST_KEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINST_KEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  WriteRegDWORD HKLM "${UNINST_KEY}" "EstimatedSize" "$0"
SectionEnd

Function .onInstSuccess
  ; « Lancer Unpark à la fin » : l'installateur a déjà les droits administrateur, Unpark s'ouvre sans nouvelle demande.
  ${If} $WantLaunch == ${BST_CHECKED}
  ${AndIfNot} ${Silent}
    Exec '"$INSTDIR\Unpark.exe"'
  ${EndIf}
FunctionEnd

; ---------- Désinstallation ----------
Function un.onInit
  SetRegView 64
FunctionEnd

Section "Uninstall"
  ; v1.8.0 : ferme l'icône près de l'horloge et supprime sa tâche planifiée (\Unpark\Icone), avant d'attendre la fermeture d'Unpark.
  ${If} ${FileExists} "$INSTDIR\Unpark.exe"
    DetailPrint "Retrait de l'icône près de l'horloge…"
    ExecWait '"$INSTDIR\Unpark.exe" --retirer-icone'
  ${EndIf}
  Call un.WaitUnparkClosed
  StrCpy $R0 "non" ; « Tout annuler » fait ?

  ; 1. Réglages Windows (le mode silencieux n'y touche pas : choix prudent).
  ${IfNot} ${Silent}
  ${AndIf} ${FileExists} "$INSTDIR\Unpark.exe"
    MessageBox MB_YESNO|MB_ICONQUESTION "Remettre les réglages Windows comme avant Unpark ?$\r$\n$\r$\nOui : « Tout annuler » remet chaque réglage modifié par Unpark à sa valeur d'origine (plan d'alimentation, Gaming, démarrage…).$\r$\nNon : tes réglages actuels restent tels quels." IDNO skipRevert
      DetailPrint "Tout annuler…"
      ExecWait '"$INSTDIR\Unpark.exe" --tout-annuler' $0
      ${If} $0 == 0
        StrCpy $R0 "oui"
      ${Else}
        MessageBox MB_YESNO|MB_ICONEXCLAMATION "Certains réglages n'ont pas pu être remis (voir le message précédent).$\r$\n$\r$\nContinuer la désinstallation quand même ?" IDYES skipRevert
        Abort "Désinstallation annulée : réglages à vérifier."
      ${EndIf}
    skipRevert:
  ${EndIf}

  ; 2. Données (%AppData%\Unpark de l'utilisateur qui désinstalle) : question séparée, « garder » par défaut.
  SetShellVarContext current
  ${IfNot} ${Silent}
  ${AndIf} ${FileExists} "$APPDATA\Unpark\*.*"
    ${If} $R0 == "oui"
      MessageBox MB_YESNO|MB_ICONQUESTION|MB_DEFBUTTON2 "Supprimer aussi tes données Unpark ?$\r$\n$\r$\n(sauvegarde « Tout annuler » dans C:\ProgramData\Unpark ; journaux, préférences et dernier diagnostic dans %AppData%\Unpark.)$\r$\n$\r$\nNon : elles sont gardées, et reprises si tu réinstalles Unpark." IDNO keepData
    ${Else}
      MessageBox MB_YESNO|MB_ICONEXCLAMATION|MB_DEFBUTTON2 "Supprimer aussi tes données Unpark ?$\r$\n$\r$\n(sauvegarde « Tout annuler » dans C:\ProgramData\Unpark ; journaux, préférences et dernier diagnostic dans %AppData%\Unpark.)$\r$\n$\r$\nAttention : les réglages n'ont pas été remis. Sans cette sauvegarde, ils ne pourront plus être annulés automatiquement. Conseil : Non." IDNO keepData
    ${EndIf}
      ${If} ${FileExists} "$INSTDIR\Unpark.exe"
        ExecWait '"$INSTDIR\Unpark.exe" --supprimer-sauvegarde' $0
      ${EndIf}
      RMDir /r "$APPDATA\Unpark"
      DetailPrint "Données Unpark supprimées"
    keepData:
  ${EndIf}

  ; 3. Appli : seulement ses propres fichiers (jamais tout le dossier, qui a pu être choisi ailleurs).
  Delete "$INSTDIR\Unpark.exe"
  Delete "$INSTDIR\Unpark.exe.old"
  Delete "$INSTDIR\Unpark.exe.new"
  Delete "$INSTDIR\LICENSE.txt"
  Delete "$INSTDIR\uninstall.exe"
  RMDir "$INSTDIR"

  SetShellVarContext all
  Delete "$SMPROGRAMS\Unpark.lnk"
  Delete "$DESKTOP\Unpark.lnk"

  DeleteRegKey HKLM "${UNINST_KEY}"
SectionEnd
