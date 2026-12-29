# Run from the repository root with both tested artifacts in bin/.
[CmdletBinding()]
param(
    [Parameter(Mandatory, ParameterSetName='Publish')][string]$Tag,
    [Parameter(Mandatory, ParameterSetName='Preview')][switch]$Preview
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = $env:GITHUB_REPOSITORY
$commit = $env:GITHUB_SHA
if (!$repo -or !$commit) { throw 'Missing Actions repository or commit.' }

$linuxVersion = (Get-Content linux/VERSION -Raw).Trim()
$zip = "ShutdownTimer-$linuxVersion-Windows-x64.zip"
$deb = "shutdown-timer_${linuxVersion}_all.deb"
$arch = "shutdown-timer-$linuxVersion-1-any.pkg.tar.xz"
$linux = 'shutdown-timer', $deb, $arch
$files = @('ShutdownTimer.exe', 'SHA256SUMS.txt', 'LICENSE', 'SHA256SUMS', $zip) + $linux
$hashes = @{}
foreach ($name in $files) {
    $hashes[$name] = (Get-FileHash "bin/$name" -Algorithm SHA256).Hash.ToLowerInvariant()
}
$hash = $hashes['ShutdownTimer.exe']
if ((Get-Content bin/SHA256SUMS.txt -Raw).TrimEnd() -cne "$hash  ShutdownTimer.exe") {
    throw 'Incorrect SHA256SUMS.txt for this build.'
}

$exe = [version](Get-Item bin/ShutdownTimer.exe).VersionInfo.FileVersion
$version = $exe.ToString(3)
if ($linuxVersion -cne $version) { throw 'Windows and Linux version mismatch.' }
$expected = $linux | ForEach-Object { "$($hashes[$_])  $_" }
if (((Get-Content bin/SHA256SUMS) -join "`n") -cne ($expected -join "`n")) {
    throw 'Incorrect Linux SHA256SUMS for this build.'
}
$archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path "bin/$zip").Path)
try {
    if ($archive.Entries.Count -ne 3) { throw 'Unexpected Windows ZIP contents.' }
    foreach ($item in 'ShutdownTimer.exe','SHA256SUMS.txt','LICENSE') {
        $stream = $archive.GetEntry($item).Open()
        try {
            if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne $hashes[$item]) {
                throw "Windows ZIP mismatch for $item"
            }
        } finally { $stream.Dispose() }
    }
} finally { $archive.Dispose() }
$expected += "$hash  ShutdownTimer.exe", "$($hashes[$zip])  $zip"
$expected | Set-Content bin/SHA256SUMS -Encoding ascii
$hashes['SHA256SUMS'] = (Get-FileHash bin/SHA256SUMS -Algorithm SHA256).Hash.ToLowerInvariant()
if ($exe.Revision -ne 0 -or [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path bin/ShutdownTimer.exe)).Version -ne $exe) {
    throw 'Expected matching assembly and file versions in X.Y.Z.0 format.'
}
if ($Preview) {
    $Tag = "preview-$env:GITHUB_RUN_ID-$env:GITHUB_RUN_ATTEMPT"
} elseif ($Tag -cne "v$version" -or $env:GITHUB_REF -cne "refs/tags/$Tag" -or $env:GITHUB_EVENT_NAME -ne 'push') {
    throw "Only a push of v$version matching the tested EXE can publish this build."
}

$sections = (Get-Content CHANGELOG.md -Raw) -split '(?m)^## '
$entry = @($sections | Where-Object { ($_.Split("`n")[0]).Trim() -ceq $version })
if ($entry.Count -ne 1) { throw "Expected one CHANGELOG.md section for $version." }
$changes = ($entry[0] -replace '^[^\r\n]*', '').Trim()
if (!$changes) { throw "No changes listed for $version." }

$url = "https://github.com/$repo"
$notes = @"
[**Download / Скачать ShutdownTimer.exe**]($url/releases/download/$Tag/ShutdownTimer.exe) · [Windows x64 ZIP]($url/releases/download/$Tag/$zip) · Windows 10 / 11 · MIT

Linux · [Debian / Ubuntu]($url/releases/download/$Tag/$deb) · [CachyOS]($url/releases/download/$Tag/$arch) · [Installation / Установка]($url/blob/$Tag/linux/README.md)

**Save your work before shutdown or restart. Windows will force applications to close.**
**Перед выключением или перезагрузкой сохраните документы. Windows закроет приложения принудительно.**

### Changes / Что нового

$changes

### SHA-256

    $hash  ShutdownTimer.exe
    $($hashes[$zip])  $zip
    $($hashes[$deb])  $deb
    $($hashes[$arch])  $arch
    $($hashes['shutdown-timer'])  shutdown-timer

[Windows and Linux builds]($url/actions/runs/$env:GITHUB_RUN_ID)
"@

$api = "repos/$repo/releases"
function Confirm-ReleaseTag {
    $sha = gh api "repos/$repo/commits/$Tag" --jq .sha
    if ($sha -ne $commit) { throw "$Tag no longer points to the tested commit." }
}

if (!$Preview) {
    Confirm-ReleaseTag
    $latest = gh api "$api/latest" --jq .tag_name
    if ($latest -ceq $Tag) { Write-Host "$Tag already published."; return }
    if ([version]$latest.TrimStart('v') -ge [version]$version) { throw "Latest release is already $latest." }
}

# Keep incomplete uploads private. Only touch the draft created by this run.
$draft = gh api $api -X POST -f "tag_name=$Tag" -f "target_commitish=$commit" `
    -f "name=Shutdown Timer $Tag" -f "body=$notes" -F draft=true | ConvertFrom-Json
if (!$draft.draft -or !$draft.id -or $draft.tag_name -cne $Tag) { throw 'Unexpected draft response.' }
$endpoint = "$api/$($draft.id)"
try {
    $paths = $files | ForEach-Object { "bin/$_" }
    gh release upload $Tag @paths --repo $repo
    $release = gh api $endpoint | ConvertFrom-Json
    if (!$release.draft -or $release.assets.Count -ne $files.Count -or !$release.body.Contains($hash)) {
        throw 'Incomplete draft.'
    }
    foreach ($name in $files) {
        $asset = $release.assets | Where-Object name -CEQ $name
        if ($asset.state -ne 'uploaded' -or $asset.digest -cne "sha256:$($hashes[$name])") {
            throw "Upload verification failed for $name."
        }
        Write-Host "Verified $name $($asset.digest)"
    }
    if (!$Preview) {
        Confirm-ReleaseTag
        $published = gh api $endpoint -X PATCH -F draft=false -f make_latest=true | ConvertFrom-Json
        if ($published.draft -or $published.tag_name -cne $Tag) { throw 'Publication failed.' }
        Write-Host "Published $($published.html_url)"
    }
} finally {
    if ($Preview) {
        gh api $endpoint -X DELETE
        Write-Host "Removed temporary draft $Tag."
    }
}
