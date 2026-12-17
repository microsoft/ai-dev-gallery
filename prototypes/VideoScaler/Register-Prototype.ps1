# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.
<#
.SYNOPSIS
Registers one built prototype application for the current user.
.DESCRIPTION
Registers the sparse package from a complete output directory. It does not
enable Developer Mode, change execution policy, or install provider packages.
.PARAMETER Directory
The complete UI or checks output directory containing AppxManifest.xml.
.EXAMPLE
powershell -NoProfile -File .\Register-Prototype.ps1 -Directory .\VideoScalerPrototype\bin\x64\Release\net9.0-windows10.0.26100.0\win-x64
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Directory)

$ErrorActionPreference = 'Stop'
$path = (Resolve-Path -LiteralPath $Directory).Path
$manifest = Join-Path $path 'AppxManifest.xml'
if (-not (Test-Path -LiteralPath $manifest)) {
    throw 'Select the complete built application directory containing AppxManifest.xml.'
}

Add-AppxPackage -Path $manifest -ExternalLocation $path -Register
Write-Output 'Registered the selected prototype application for the current user.'
