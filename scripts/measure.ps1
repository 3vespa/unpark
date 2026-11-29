# Mesures de performance d'Unpark, à lancer sur le PC Windows (PowerShell en ADMINISTRATEUR, pour éviter la fenêtre UAC).
#
#   Set-ExecutionPolicy -Scope Process Bypass        # autorise les scripts dans cette fenêtre seulement
#   .\measure.ps1 -Exe .\Unpark-v0.10.1.exe
#   .\measure.ps1 -Exe .\A.exe, .\B.exe -Runs 5
#
# Fichier enregistré en UTF-8 avec BOM : sans BOM, Windows PowerShell 5.1 le lit en ANSI et casse les accents.
# Un exe qui plante ne bloque pas les autres : il est noté en erreur dans le tableau, et les mesures continuent.
#
# Pour chaque exe :
#   - Lancement : temps entre le lancement et la fenêtre affichée, puis la fenêtre UTILISABLE
#     (menu présent et interface qui répond : elle traite un message en moins de 50 ms).
#     Le 1er lancement d'un nouvel exe est à part (Windows et .NET préparent des fichiers) ; ensuite, médiane des suivants.
#   - Mémoire au repos : mémoire utilisée (working set) et privée, après -IdleSeconds secondes sans rien faire.
#   - Changement de page : clic sur chaque entrée du menu, temps jusqu'à ce que l'interface réponde de nouveau.
#     Deux tours : 1re ouverture de chaque page, puis 2e ouverture (page déjà construite).
#   - Taille de l'exe.
#   - Auto-test (v0.11.0 et plus) AVANT les mesures : « Unpark.exe --selftest » charge tous les XAML et toutes les fenêtres ;
#     un exe qui échoue (bibliothèque manquante…) n'est pas mesuré, le rapport est affiché.
#   - À la fin : erreurs .NET / plantages d'Unpark notés par Windows pendant la session (ex. erreur à la fermeture).
# Ne modifie rien sur le PC : Unpark est seulement ouvert, parcouru, puis fermé. Résultats : tableau + fichier CSV sur le Bureau.
param(
    [Parameter(Mandatory = $true)][string[]]$Exe,
    [int]$Runs = 5,
    [int]$IdleSeconds = 20,
    [int]$TimeoutSeconds = 60
)
$ErrorActionPreference = 'Stop'

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { Write-Host "Lance PowerShell en administrateur (Unpark demande les droits admin : sinon la fenêtre UAC fausse les temps)." -ForegroundColor Red; exit 1 }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
# Relancé dans la même fenêtre : le type existe déjà (Add-Type échouerait).
if (-not ('UnparkMeasure' -as [type])) {
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class UnparkMeasure {
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
    // true si la fenêtre a traité un message (WM_NULL) en moins de timeoutMs : son fil d'interface n'est pas bloqué.
    public static bool Responds(IntPtr hwnd, uint timeoutMs) {
        IntPtr r;
        return SendMessageTimeout(hwnd, 0x0000, IntPtr.Zero, IntPtr.Zero, 0x0002 /*SMTO_ABORTIFHUNG*/, timeoutMs, out r) != IntPtr.Zero;
    }
}
"@
}

function Get-Median([double[]]$values) {
    if ($values.Count -eq 0) { return [double]::NaN }
    $s = $values | Sort-Object
    $n = $s.Count
    if ($n % 2 -eq 1) { return $s[[int][Math]::Floor($n / 2)] }
    return ($s[$n / 2 - 1] + $s[$n / 2]) / 2
}

function Find-NavItems($hwnd) {
    $root = [Windows.Automation.AutomationElement]::FromHandle($hwnd)
    $listCond = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::List)
    $list = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $listCond)
    if ($null -eq $list) { return @() }
    $itemCond = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)
    return @($list.FindAll([Windows.Automation.TreeScope]::Children, $itemCond))
}

function Get-ItemTitle($item) {
    $textCond = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Text)
    $texts = @($item.FindAll([Windows.Automation.TreeScope]::Descendants, $textCond) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -match '\p{L}{2}' })
    if ($texts.Count -gt 0) { return $texts[-1] }
    return $item.Current.Name
}

function Stop-Unpark($proc) {
    if ($proc.HasExited) { return }
    [void]$proc.CloseMainWindow()
    if (-not $proc.WaitForExit(8000)) { $proc.Kill(); [void]$proc.WaitForExit(5000) }
}

$sessionStart = Get-Date
$rows = @()
foreach ($path in $Exe) {
    if (-not (Test-Path $path)) { Write-Host "Introuvable : $path" -ForegroundColor Red; continue }
    $full = (Resolve-Path $path).Path
    $name = Split-Path $full -Leaf
    $sizeMb = [Math]::Round((Get-Item $full).Length / 1MB, 1)
    $procName = [IO.Path]::GetFileNameWithoutExtension($full)
    Write-Host "`n=== $name ($sizeMb Mo)" -ForegroundColor Cyan
    $running = Get-Process -Name $procName -ErrorAction SilentlyContinue
    if ($running) { Write-Host "$name est déjà ouvert : ferme-le, puis relance le script pour cet exe. Exe suivant." -ForegroundColor Red; continue }

    $windowMs = @(); $readyMs = @(); $first = $null
    $memWs = $null; $memPriv = $null; $pages = @{}; $failure = $null
    try {
    # Auto-test de démarrage (versions 0.11.0 et plus) : tous les XAML et toutes les fenêtres, sans rien afficher.
    $version = $null
    [void][version]::TryParse(((Get-Item $full).VersionInfo.ProductVersion -split '[+-]')[0], [ref]$version)
    if ($version -and $version -ge [version]'0.11.0') {
        $report = Join-Path $env:TEMP ("unpark-selftest-{0}.txt" -f [guid]::NewGuid().ToString('N'))
        $st = Start-Process -FilePath $full -ArgumentList "--selftest=`"$report`"" -PassThru
        if (-not $st.WaitForExit(120000)) { $st.Kill(); throw "auto-test sans réponse après 2 min" }
        $detail = if (Test-Path $report) { Get-Content $report -Encoding UTF8 } else { @("(pas de rapport)") }
        if ($st.ExitCode -ne 0) {
            $detail | Where-Object { $_ -match '^ÉCHEC|^Résultat' } | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
            throw "auto-test en échec (code $($st.ExitCode)) : rapport complet dans $report"
        }
        Write-Host ("Auto-test : OK ({0} vérifications)" -f @($detail | Where-Object { $_ -match '^OK' }).Count) -ForegroundColor Green
        Remove-Item $report -ErrorAction SilentlyContinue
    } else {
        Write-Host "Auto-test : non disponible avant la v0.11.0"
    }
    for ($run = 1; $run -le $Runs; $run++) {
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process -FilePath $full -WorkingDirectory (Split-Path $full) -PassThru
        $tWindow = $null; $tReady = $null
        while ($sw.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
            $p.Refresh()
            if ($p.HasExited) { throw "$name s'est fermé pendant le lancement (code $($p.ExitCode))." }
            $h = $p.MainWindowHandle
            if ($h -ne [IntPtr]::Zero) {
                if ($null -eq $tWindow) { $tWindow = $sw.Elapsed.TotalMilliseconds }
                if ((Find-NavItems $h).Count -gt 0 -and [UnparkMeasure]::Responds($h, 50)) { $tReady = $sw.Elapsed.TotalMilliseconds; break }
            }
            Start-Sleep -Milliseconds 15
        }
        if ($null -eq $tReady) { Stop-Unpark $p; throw "$name : fenêtre pas utilisable après $TimeoutSeconds s." }
        Write-Host ("Lancement {0}/{1} : fenêtre {2:N0} ms, utilisable {3:N0} ms" -f $run, $Runs, $tWindow, $tReady)
        if ($run -eq 1) { $first = [pscustomobject]@{ Window = $tWindow; Ready = $tReady } }
        else { $windowMs += $tWindow; $readyMs += $tReady }

        if ($run -eq $Runs) {
            # Dernier lancement : mémoire au repos, puis changements de page.
            Write-Host "Mémoire : $IdleSeconds s sans rien faire…"
            Start-Sleep -Seconds $IdleSeconds
            $p.Refresh()
            $memWs = [Math]::Round($p.WorkingSet64 / 1MB, 0)
            $memPriv = [Math]::Round($p.PrivateMemorySize64 / 1MB, 0)
            $h = $p.MainWindowHandle
            foreach ($round in 1, 2) {
                foreach ($item in (Find-NavItems $h)) {
                    $title = Get-ItemTitle $item
                    $sel = $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)
                    $t = [Diagnostics.Stopwatch]::StartNew()
                    $sel.Select()
                    [void][UnparkMeasure]::Responds($h, 10000)
                    $ms = $t.Elapsed.TotalMilliseconds
                    if (-not $pages.ContainsKey($title)) { $pages[$title] = @{} }
                    $pages[$title][$round] = $ms
                    Start-Sleep -Milliseconds 600   # laisse finir les chargements en arrière-plan avant la page suivante
                }
            }
        }
        Stop-Unpark $p
        Start-Sleep -Seconds 2
    }
    } catch {
        $failure = $_.Exception.Message
        Write-Host "ÉCHEC : $failure" -ForegroundColor Red
        Get-Process -Name $procName -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill() } catch { } }
    }

    $pageFirst = @($pages.Values | ForEach-Object { $_[1] } | Where-Object { $null -ne $_ })
    $pageAgain = @($pages.Values | ForEach-Object { $_[2] } | Where-Object { $null -ne $_ })
    $fmt = { param($v) if ($null -eq $v -or [double]::IsNaN([double]$v)) { '—' } else { [Math]::Round([double]$v) } }
    $row = [pscustomobject]@{
        Exe                          = $name
        'Erreur'                     = $(if ($failure) { $failure } else { '' })
        'Taille (Mo)'                = $sizeMb
        '1er lancement : fenêtre (ms)'    = & $fmt $first.Window
        '1er lancement : utilisable (ms)' = & $fmt $first.Ready
        'Fenêtre, médiane (ms)'      = & $fmt (Get-Median $windowMs)
        'Utilisable, médiane (ms)'   = & $fmt (Get-Median $readyMs)
        'Mémoire au repos (Mo)'      = $(if ($null -ne $memWs) { $memWs } else { '—' })
        'Mémoire privée (Mo)'        = $(if ($null -ne $memPriv) { $memPriv } else { '—' })
        'Page, 1re ouverture : médiane (ms)' = & $fmt (Get-Median $pageFirst)
        'Page, 1re ouverture : pire (ms)'    = & $fmt $(if ($pageFirst.Count) { ($pageFirst | Measure-Object -Maximum).Maximum } else { $null })
        'Page, 2e ouverture : médiane (ms)'  = & $fmt (Get-Median $pageAgain)
    }
    $rows += $row
    Write-Host "`nDétail par page (1re / 2e ouverture, ms) :"
    foreach ($k in $pages.Keys) { Write-Host ("  {0,-24} {1,7:N0} / {2,7:N0}" -f $k, $pages[$k][1], $pages[$k][2]) }
    if ($pages.Count -eq 0) { Write-Host "  (aucune)" }
}

# Erreurs notées par Windows pendant la session : erreurs .NET (« .NET Runtime ») et plantages (« Application Error »).
try {
    $names = @($Exe | ForEach-Object { [IO.Path]::GetFileName($_) })
    $events = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime', 'Application Error'; StartTime = $sessionStart } -ErrorAction SilentlyContinue |
        Where-Object { $m = $_.Message; $names | Where-Object { $m -match [regex]::Escape($_) } })
    Write-Host "`n=== Erreurs notées par Windows pendant la session : $($events.Count)" -ForegroundColor $(if ($events.Count) { 'Yellow' } else { 'Green' })
    foreach ($ev in $events | Select-Object -First 5) {
        $lines = ($ev.Message -split "`r?`n" | Where-Object { $_ -match 'Exception|Application|Message|ModuleUninitializer|type_info' } | Select-Object -First 4) -join ' | '
        Write-Host ("  {0:HH:mm:ss} {1} : {2}" -f $ev.TimeCreated, $ev.ProviderName, $lines)
    }
} catch {
    Write-Host "Journal Windows illisible : $($_.Exception.Message)"
}

Write-Host "`n=== Résultats" -ForegroundColor Green
$rows | Format-List
$csv = Join-Path ([Environment]::GetFolderPath('Desktop')) ("unpark-mesures-{0:yyyyMMdd-HHmm}.csv" -f (Get-Date))
$rows | Export-Csv -Path $csv -NoTypeInformation -Encoding UTF8 -Delimiter ';'
Write-Host "Résultats enregistrés : $csv"
