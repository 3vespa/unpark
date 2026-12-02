# Variantes du plan d'alimentation à comparer en jeu (même protocole pour chacune). À lancer sur le PC Windows,
# dans un PowerShell en ADMINISTRATEUR :
#
#   Set-ExecutionPolicy -Scope Process Bypass        # autorise les scripts dans cette fenêtre seulement
#   .\power-variants.ps1 -Installer                  # crée les plans de test (rien n'est activé)
#   .\power-variants.ps1 -Utiliser V2                # active une variante (voir la liste ci-dessous)
#   .\power-variants.ps1 -Exporter                   # écrit les vraies valeurs de chaque plan sur le Bureau (à m'envoyer)
#   .\power-variants.ps1 -Retirer                    # remet ton plan et ton mode d'origine, supprime les plans de test
#
# Variantes (toutes sur secteur ; « mode » = Paramètres → Système → Alimentation → Mode d'alimentation) :
#   Equilibre   plan Équilibré de Windows, mode par défaut                     (référence 1)
#   Unpark      plan Unpark Performance actuel, s'il est installé              (référence 2)
#   V1          plan Équilibré + mode « Meilleures performances »              (aucun plan créé)
#   V2          copie d'Équilibré, cœurs jamais stationnés (cœurs actifs min 100 %) + mode « Meilleures performances »
#   V3          V2 + préférence performances/énergie à 10 (réactif) + boost « Agressif »
# Ce qui n'est PAS dans les variantes : état minimal du processeur à 100 % (fréquence plancher), ASPM, USB, disque, veille.
#
# Le mode « Meilleures performances » passe par la fonction de Windows utilisée par Paramètres (PowerSetActiveOverlayScheme).
# Windows ne l'applique parfois qu'au plan Équilibré lui-même : le script affiche s'il est vraiment en place (« mode en vigueur »).
# Fichier enregistré en UTF-8 avec BOM (sinon Windows PowerShell 5.1 casse les accents).
param(
    [switch]$Installer,
    [ValidateSet('Equilibre', 'Unpark', 'V1', 'V2', 'V3')][string]$Utiliser,
    [switch]$Exporter,
    [switch]$Retirer
)
$ErrorActionPreference = 'Stop'

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { Write-Host "Lance ce script dans un PowerShell en administrateur." -ForegroundColor Red; exit 1 }

Add-Type -Namespace UnparkTest -Name Power -MemberDefinition @'
[DllImport("powrprof.dll")] public static extern uint PowerGetActualOverlayScheme(out Guid overlay);
[DllImport("powrprof.dll")] public static extern uint PowerSetActiveOverlayScheme(Guid overlay);
[DllImport("powrprof.dll")] public static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
[DllImport("powrprof.dll")] public static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
[DllImport("kernel32.dll")] public static extern IntPtr LocalFree(IntPtr p);
'@

$Balanced = [Guid]'381b4222-f694-41f0-9685-ff5bb260df2e'
$UnparkPlan = [Guid]'3f6a2b8e-9d41-4c7a-b5e2-6d1f0a9c8e47'
$V2 = [Guid]'6b116a11-6f4a-4a63-bfb7-fe6c5fdbf4e1'
$V3 = [Guid]'a620c9ae-7c68-4ac2-9c0e-8d78306f2e29'
$Overlays = @{
    '00000000-0000-0000-0000-000000000000' = 'Équilibré (par défaut)'
    'ded574b5-45a0-4f42-8737-46345c09c238' = 'Meilleures performances'
    '3af9b8d9-7c97-431d-ad78-34a8bfea439f' = 'Performances équilibrées'
    '961cc777-2547-4f9d-8174-7d86181b8a7a' = "Meilleure efficacité de l'énergie"
}
$BestPerformance = [Guid]'ded574b5-45a0-4f42-8737-46345c09c238'
$DefaultOverlay = [Guid]::Empty
$Sub = [Guid]'54533251-82be-4824-96c1-47b60b740d00'
$Settings = [ordered]@{
    'Cœurs actifs minimum (%)'               = '0cc5b647-c1df-4637-891a-dec35c318583'
    'Cœurs actifs maximum (%)'               = 'ea062031-0e34-4ff1-9b6d-eb1059334028'
    'État minimal du processeur (%)'         = '893dee8e-2bef-41e0-89c6-b55d0929964c'
    'État maximal du processeur (%)'         = 'bc5038f7-23e0-4960-96da-33abaf5935ec'
    'Mode boost (0 off, 1 on, 2 agressif…)'  = 'be337238-0d82-4146-a960-4f3749d470c7'
    'Préférence perf/énergie (EPP, 0 = perf)' = '36687f9e-e3a5-4dbf-b1dc-15eb381c6863'
    'Inactivité désactivée (1 = oui)'        = '5d76a2ca-e8c0-402f-a133-2158492d58ad'
    'Intervalle de contrôle (ms)'            = '4d2b0152-7d5c-498b-88e2-34345392a2c5'
}
$StateFile = Join-Path $env:ProgramData 'Unpark\power-variants-origine.json'

function Run-Powercfg([string[]]$arguments) {
    $out = & powercfg.exe @arguments 2>&1
    if ($LASTEXITCODE -ne 0) { throw "powercfg $($arguments -join ' ') : $out" }
    return $out
}
function Get-ActiveScheme {
    $p = [IntPtr]::Zero
    if ([UnparkTest.Power]::PowerGetActiveScheme([IntPtr]::Zero, [ref]$p) -ne 0) { throw 'Plan actif illisible.' }
    try { return [Runtime.InteropServices.Marshal]::PtrToStructure($p, [type][Guid]) } finally { [void][UnparkTest.Power]::LocalFree($p) }
}
function Get-Overlay {
    $g = [Guid]::Empty
    if ([UnparkTest.Power]::PowerGetActualOverlayScheme([ref]$g) -ne 0) { return $null }
    return $g
}
function Set-Overlay([Guid]$g) {
    $code = [UnparkTest.Power]::PowerSetActiveOverlayScheme($g)
    if ($code -ne 0) { Write-Host "Windows a refusé le mode d'alimentation (code $code) : règle-le à la main dans Paramètres → Système → Alimentation." -ForegroundColor Yellow }
}
function Overlay-Name($g) { if ($null -eq $g) { 'illisible' } elseif ($Overlays.ContainsKey("$g")) { $Overlays["$g"] } else { "$g" } }
function Scheme-Exists([Guid]$g) { (& powercfg.exe /list) -match [regex]::Escape("$g") }
function Read-Value([Guid]$scheme, [string]$setting) {
    $s = $scheme; $sub = $Sub; $id = [Guid]$setting; $v = [uint32]0
    if ([UnparkTest.Power]::PowerReadACValueIndex([IntPtr]::Zero, [ref]$s, [ref]$sub, [ref]$id, [ref]$v) -ne 0) { return '—' }
    return $v
}
function New-Variant([Guid]$guid, [string]$name, [string]$description, [hashtable]$values) {
    if (Scheme-Exists $guid) { Write-Host "$name existe déjà." ; return }
    Run-Powercfg @('/duplicatescheme', "$Balanced", "$guid") | Out-Null
    Run-Powercfg @('/changename', "$guid", $name, $description) | Out-Null
    foreach ($k in $values.Keys) { Run-Powercfg @('/setacvalueindex', "$guid", "$Sub", $k, "$($values[$k])") | Out-Null }
    Write-Host "✓ $name créé" -ForegroundColor Green
}

if ($Installer) {
    if (-not (Test-Path $StateFile)) {
        New-Item -ItemType Directory -Force -Path (Split-Path $StateFile) | Out-Null
        @{ Plan = "$(Get-ActiveScheme)"; Overlay = "$(Get-Overlay)" } | ConvertTo-Json | Set-Content -Encoding UTF8 $StateFile
        Write-Host "Plan et mode d'origine mémorisés ($StateFile)."
    }
    $parking = @{ '0cc5b647-c1df-4637-891a-dec35c318583' = 100 }
    New-Variant $V2 'Unpark Test V2' "Équilibré, cœurs jamais stationnés (test)" $parking
    New-Variant $V3 'Unpark Test V3' "Équilibré, cœurs jamais stationnés, EPP 10, boost agressif (test)" ($parking + @{
        '36687f9e-e3a5-4dbf-b1dc-15eb381c6863' = 10
        'be337238-0d82-4146-a960-4f3749d470c7' = 2
    })
    Write-Host "Rien n'est activé. Utilise ensuite : .\power-variants.ps1 -Utiliser Equilibre|Unpark|V1|V2|V3"
}

if ($Utiliser) {
    switch ($Utiliser) {
        'Equilibre' { $plan = $Balanced; $overlay = $DefaultOverlay }
        'Unpark' { $plan = $UnparkPlan; $overlay = $DefaultOverlay }
        'V1' { $plan = $Balanced; $overlay = $BestPerformance }
        'V2' { $plan = $V2; $overlay = $BestPerformance }
        'V3' { $plan = $V3; $overlay = $BestPerformance }
    }
    if (-not (Scheme-Exists $plan)) { Write-Host "Plan absent : lance d'abord -Installer (ou installe Unpark Performance dans l'appli)." -ForegroundColor Red; exit 1 }
    Run-Powercfg @('/setactive', "$plan") | Out-Null
    Set-Overlay $overlay
    Start-Sleep -Seconds 2
    $active = Get-ActiveScheme; $now = Get-Overlay
    Write-Host "Variante $Utiliser : plan actif $active, mode en vigueur : $(Overlay-Name $now)"
    if ("$now" -ne "$overlay") { Write-Host "Attention : le mode voulu ($(Overlay-Name $overlay)) n'est pas en vigueur sur ce plan. Note-le avec tes résultats." -ForegroundColor Yellow }
    Write-Host "Attends 1 minute avant le premier passage (le processeur se stabilise)."
}

if ($Exporter) {
    $file = Join-Path ([Environment]::GetFolderPath('Desktop')) "unpark-plans-$(Get-Date -Format 'yyyyMMdd-HHmm').txt"
    $lines = @("Plans d'alimentation (valeurs sur secteur) — $(Get-Date -Format 'dd/MM/yyyy HH:mm')",
               "Processeur : $((Get-CimInstance Win32_Processor | Select-Object -First 1).Name)",
               "Windows : $((Get-CimInstance Win32_OperatingSystem).Caption) $((Get-CimInstance Win32_OperatingSystem).BuildNumber)",
               "Plan actif : $(Get-ActiveScheme) ; mode en vigueur : $(Overlay-Name (Get-Overlay))", '')
    $plans = [ordered]@{ 'Équilibré' = $Balanced; 'Unpark Performance' = $UnparkPlan; 'Unpark Test V2' = $V2; 'Unpark Test V3' = $V3 }
    foreach ($name in $plans.Keys) {
        if (-not (Scheme-Exists $plans[$name])) { $lines += "== $name : absent"; continue }
        $lines += "== $name"
        foreach ($k in $Settings.Keys) { $lines += ('   {0,-42} {1}' -f $k, (Read-Value $plans[$name] $Settings[$k])) }
    }
    $lines += '', '(Le mode « Meilleures performances » s''ajoute par-dessus le plan : ses valeurs ne sont pas dans ce tableau.)'
    $lines | Set-Content -Encoding UTF8 $file
    $lines | ForEach-Object { Write-Host $_ }
    Write-Host "`nEnregistré : $file" -ForegroundColor Green
}

if ($Retirer) {
    $plan = $Balanced; $overlay = $DefaultOverlay
    if (Test-Path $StateFile) {
        $state = Get-Content $StateFile -Raw | ConvertFrom-Json
        $plan = [Guid]$state.Plan
        if ($state.Overlay) { $overlay = [Guid]$state.Overlay }
    }
    if ($plan -eq $V2 -or $plan -eq $V3 -or -not (Scheme-Exists $plan)) { $plan = $Balanced }
    Run-Powercfg @('/setactive', "$plan") | Out-Null
    Set-Overlay $overlay
    foreach ($g in @($V2, $V3)) { if (Scheme-Exists $g) { Run-Powercfg @('/delete', "$g") | Out-Null } }
    if (Test-Path $StateFile) { Remove-Item $StateFile }
    Write-Host "✓ Plan d'origine ($plan) et mode d'origine ($(Overlay-Name (Get-Overlay))) remis, plans de test supprimés." -ForegroundColor Green
}

if (-not ($Installer -or $Utiliser -or $Exporter -or $Retirer)) {
    Write-Host 'Options : -Installer, -Utiliser Equilibre|Unpark|V1|V2|V3, -Exporter, -Retirer (voir l''en-tête du script).'
}
