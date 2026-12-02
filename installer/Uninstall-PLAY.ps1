#Requires -Version 5.1
<#
.SYNOPSIS
    Removes PLAY and, optionally, its trusted test certificate.

.PARAMETER RemoveCertificate
    Also remove the PLAY test certificate from LocalMachine\TrustedPeople.
    Requires administrator rights.
#>
[CmdletBinding()]
param(
    [switch]$RemoveCertificate
)

$ErrorActionPreference = 'Stop'

$PackageName    = '0D6489B6-D174-4D4F-B72C-8F29A31A8F27'
$CertThumbprint = '1D1EA52B7A38A3EDBEA1BC05C7A28DC915EB8DFB'

$package = Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue
if ($package) {
    Write-Host ("Removing PLAY {0}..." -f $package.Version)
    Remove-AppxPackage -Package $package.PackageFullName
    Write-Host 'PLAY removed.'
}
else {
    Write-Host 'PLAY is not installed.'
}

if ($RemoveCertificate) {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        Write-Host 'Administrator rights are required to remove the certificate. Re-run elevated.'
        exit 1
    }

    $store = New-Object System.Security.Cryptography.X509Certificates.X509Store('TrustedPeople', 'LocalMachine')
    $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
    try {
        $found = @()
        foreach ($existing in $store.Certificates) {
            if ($existing.Thumbprint -eq $CertThumbprint) { $found += $existing }
        }

        foreach ($existing in $found) { $store.Remove($existing) }

        if ($found.Count -gt 0) {
            Write-Host 'Removed the PLAY test certificate.'
        }
        else {
            Write-Host 'The PLAY test certificate is not trusted.'
        }
    }
    finally {
        $store.Close()
    }
}
