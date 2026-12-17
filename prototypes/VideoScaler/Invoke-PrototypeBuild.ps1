# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.
<#
.SYNOPSIS
Builds the isolated VideoScaler prototype and its checks.
.DESCRIPTION
Uses the SDK and package settings beside this script without changing Gallery.
Builds locally; it does not register packages or deploy to a device.
.PARAMETER Platform
The target architecture: x64 or ARM64.
.PARAMETER Configuration
The build configuration: Debug or Release.
.EXAMPLE
pwsh -File .\Invoke-PrototypeBuild.ps1 -Platform x64 -Configuration Release
#>
[CmdletBinding()]
param(
    [ValidateSet('x64', 'ARM64')][string]$Platform = 'x64',
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$runtime = 'win-' + $Platform.ToLowerInvariant()
Push-Location $PSScriptRoot
try {
    foreach ($project in @('VideoScalerPrototype', 'VideoScalerPrototype.Checks')) {
        & dotnet build (Join-Path $project "$project.csproj") -c $Configuration "-p:Platform=$Platform" -r $runtime --nologo
        if ($LASTEXITCODE -ne 0) {
            throw "Build failed: $project"
        }
    }
}
finally {
    Pop-Location
}
