[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Restaurant', 'TeaCenter')]
    [string] $ProfileKey,

    [Parameter(Mandatory = $true)]
    [string] $Server,

    [Parameter(Mandatory = $true)]
    [string] $Database,

    [switch] $WindowsAuthentication,

    [string] $SqlUsername
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Data
Add-Type -AssemblyName System.Security

$builder = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
$builder['Data Source'] = $Server
$builder['Initial Catalog'] = $Database
$builder['TrustServerCertificate'] = $true
$builder['Encrypt'] = $true

$passwordPointer = [IntPtr]::Zero
$tempPath = $null
try {
    if ($WindowsAuthentication) {
        $builder['Integrated Security'] = $true
    }
    else {
        if ([string]::IsNullOrWhiteSpace($SqlUsername)) {
            $SqlUsername = Read-Host 'SQL username'
        }

        $securePassword = Read-Host 'SQL password' -AsSecureString
        $passwordPointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword)
        $builder['User ID'] = $SqlUsername
        $builder['Password'] = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($passwordPointer)
    }

    $clearBytes = [Text.Encoding]::UTF8.GetBytes($builder.ConnectionString)
    $entropy = [Text.Encoding]::UTF8.GetBytes('Nexora.PointOfSale.ConnectionProfiles.v1')
    try {
        $protectedBytes = [Security.Cryptography.ProtectedData]::Protect(
            $clearBytes,
            $entropy,
            [Security.Cryptography.DataProtectionScope]::CurrentUser)

        $profileFolder = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Nexora\ConnectionProfiles'
        [IO.Directory]::CreateDirectory($profileFolder) | Out-Null
        $profilePath = Join-Path $profileFolder ($ProfileKey + '.bin')
        $tempPath = $profilePath + '.tmp-' + [Guid]::NewGuid().ToString('N')
        [IO.File]::WriteAllBytes($tempPath, $protectedBytes)
        if ([IO.File]::Exists($profilePath)) {
            [IO.File]::Replace($tempPath, $profilePath, $null)
        }
        else {
            [IO.File]::Move($tempPath, $profilePath)
        }
        Write-Host "Saved DPAPI-protected profile '$ProfileKey' to $profilePath"
    }
    finally {
        if ($clearBytes) { [Array]::Clear($clearBytes, 0, $clearBytes.Length) }
        if ($protectedBytes) { [Array]::Clear($protectedBytes, 0, $protectedBytes.Length) }
        if ($entropy) { [Array]::Clear($entropy, 0, $entropy.Length) }
    }
}
finally {
    $builder['Password'] = [string]::Empty
    if ($tempPath -and [IO.File]::Exists($tempPath)) {
        [IO.File]::Delete($tempPath)
    }
    if ($passwordPointer -ne [IntPtr]::Zero) {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($passwordPointer)
    }
}
