param([string]$ArchivePath)

$ErrorActionPreference = 'Stop'
$version = 'v0.25.0'
$package = "libdatachannel-$version-windows-x64"
$archiveHash = '9B7B0BC1446AF329290ADCCDE2BC17034991B09EC23321E64115AC8FD9330E52'
$dllHash = '2C80EDAF1900E09D62A8CC71C5495F91C2A2B4606565A49B4C0C248DDF5BF2BC'
$destination = Join-Path (Split-Path $PSScriptRoot -Parent) 'p2p/datachannel.dll'

if (!$ArchivePath -and (Test-Path -LiteralPath $destination -PathType Leaf) -and
    (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -eq $dllHash) {
    Write-Output "libdatachannel $version is ready."
    return
}

$download = $null
$extracted = New-TemporaryFile
try {
    if (!$ArchivePath) {
        $download = New-TemporaryFile
        $uri = "https://github.com/paullouisageneau/libdatachannel/releases/download/$version/$package.zip"
        Invoke-WebRequest -Uri $uri -OutFile $download.FullName -UseBasicParsing
        $ArchivePath = $download.FullName
    }
    $archiveFile = (Resolve-Path -LiteralPath $ArchivePath).Path
    if ((Get-FileHash -LiteralPath $archiveFile -Algorithm SHA256).Hash -ne $archiveHash) {
        throw 'The libdatachannel archive does not match the expected SHA-256.'
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($archiveFile)
    try {
        $entry = $archive.GetEntry("$package/bin/datachannel.dll")
        if ($null -eq $entry) { throw 'The Windows x64 library is missing from the archive.' }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $extracted.FullName, $true)
    }
    finally { $archive.Dispose() }

    if ((Get-FileHash -LiteralPath $extracted.FullName -Algorithm SHA256).Hash -ne $dllHash) {
        throw 'The libdatachannel library does not match the expected SHA-256.'
    }
    Copy-Item -LiteralPath $extracted.FullName -Destination $destination -Force
    Write-Output "libdatachannel $version is ready."
}
finally {
    if ($null -ne $download) { Remove-Item -LiteralPath $download.FullName -Force }
    Remove-Item -LiteralPath $extracted.FullName -Force
}
