<#
.SYNOPSIS
    Seeds one test user per role (Admin, Manager, WarehouseWorker) via the Auth API.

.DESCRIPTION
    POSTs to /api/auth/register for each role. Safe to re-run: if the email
    is already registered (HTTP 409 from AuthController), the user is reported
    as "already exists" and seeding continues.

    Since Stage 18.5 every new registration is PendingApproval and returns
    no token. Activate the seeded accounts (SQL hint is printed at the end)
    before logging in.

    Role is sent as a number because ERP.API has no JsonStringEnumConverter:
        0 = Admin, 1 = Manager, 2 = WarehouseWorker.

.NOTES
    Prerequisites: gateway running (dotnet run --project ERP.Gateway, default
    BaseUrl http://localhost:5001) or pass -BaseUrl http://localhost:5100 for
    the monolith directly, plus the API running (dotnet run --project ERP.API)
    and the Core migration applied (dotnet ef database update --context CoreDbContext ...).

    Run from repo root:
        powershell -ExecutionPolicy Bypass -File scripts/seed-test-users.ps1
        powershell -ExecutionPolicy Bypass -File scripts/seed-test-users.ps1 -Password (ConvertTo-SecureString 'MySeed123!' -AsPlainText -Force)
#>
[CmdletBinding()]
param(
    [Parameter()]
    [SecureString]$Password = (ConvertTo-SecureString 'Erp_Test123!' -AsPlainText -Force),

    [Parameter()]
    [string]$BaseUrl = 'http://localhost:5001'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Decrypt once for the JSON payloads; release the unmanaged copy right after.
$passwordBstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Password)
$plainPassword = [Runtime.InteropServices.Marshal]::PtrToStringAuto($passwordBstr)
[Runtime.InteropServices.Marshal]::ZeroFreeBSTR($passwordBstr)

if ($plainPassword.Length -lt 8) {
    throw "Password must be at least 8 characters (RegisterRequestDto MinLength)."
}

$users = @(
    @{ FirstName = 'Іван';   LastName = 'Адмінов';   Email = 'admin@erp.local';   Role = 0; RoleName = 'Admin'; Status = 'Active' }
    @{ FirstName = 'Олена';  LastName = 'Коваль';    Email = 'manager@erp.local'; Role = 1; RoleName = 'Manager'; Status = 'Active' }
    @{ FirstName = 'Марія';  LastName = 'Петренко';  Email = 'worker@erp.local';  Role = 2; RoleName = 'WarehouseWorker'; Status = 'Active' }
)

$results = foreach ($u in $users) {
    $body = @{
        firstName = $u.FirstName
        lastName  = $u.LastName
        email     = $u.Email
        password  = $plainPassword
        role      = $u.Role
    } | ConvertTo-Json

    try {
        $null = Invoke-RestMethod -Method Post -Uri "$BaseUrl/api/auth/register" `
            -ContentType 'application/json' -Body $body
        [pscustomobject]@{ Email = $u.Email; Role = $u.RoleName; Result = 'created (pending approval)' }
    }
    catch {
        $statusCode = $null
        if ($_.Exception.Response -is [System.Net.HttpWebResponse]) {
            $statusCode = [int]$_.Exception.Response.StatusCode
        }
        if ($statusCode -eq 409) {
            [pscustomobject]@{ Email = $u.Email; Role = $u.RoleName; Result = 'already exists' }
        }
        else {
            $detail = $_.Exception.Message
            if ($_.ErrorDetails.Message) { $detail += " | $($_.ErrorDetails.Message)" }
            throw "Failed to seed '$($u.Email)' (HTTP $statusCode): $detail"
        }
    }
}

$plainPassword = $null

$results | Format-Table -AutoSize
Write-Output "Done. New accounts are PendingApproval (Stage 18.5)."
Write-Output 'Activate them in psql/DBeaver: UPDATE core."Users" SET "Status" = ''Active'' WHERE "Email" IN (''admin@erp.local'',''manager@erp.local'',''worker@erp.local'');'
Write-Output "Then log in via POST $BaseUrl/api/auth/login with any email above + the seed password."
