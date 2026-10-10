<#
.SYNOPSIS
    One-time setup for deploying Rendivo to Azure from GitHub Actions (docs/deployment.md, decision #104).

.DESCRIPTION
    Run from the repository root after `az login`, with the GitHub CLI signed in to the repository. It:
      1. registers the Azure resource providers Rendivo uses,
      2. creates the resource group and a monthly budget that emails you when anything is billed,
      3. lets the repository's `production` environment sign in to Azure with OpenID Connect, as a Contributor on the
         resource group only, so no Azure password is stored,
      4. generates the production secrets and stores them as repository secrets, without printing them.
    Running it again keeps existing secrets; -RotateSecrets replaces them, which signs everyone out and makes waiting
    outbox messages unreadable.

.EXAMPLE
    ./infra/setup.ps1 -BudgetEmail you@example.com
#>
param(
    [Parameter(Mandatory = $true)]
    [string] $BudgetEmail,

    [string] $Location = 'southeastasia',

    [string] $ResourceGroup = 'rendivo-rg',

    [string] $Repository = 'arjayrobertson/Rendivo',

    [switch] $RotateSecrets
)

$ErrorActionPreference = 'Stop'

function Invoke-Native {
    param([string] $Description, [scriptblock] $Command)
    $output = & $Command
    if ($LASTEXITCODE -ne 0) { throw "$Description failed." }
    return $output
}

function New-RandomBytes([int] $Count) {
    $bytes = New-Object byte[] $Count
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    return $bytes
}

# Letters and digits only, so it needs no escaping in a connection string; the suffix meets Azure SQL's complexity rules.
function New-SqlPassword {
    $alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789'
    $chars = (New-RandomBytes 32) | ForEach-Object { $alphabet[$_ % $alphabet.Length] }
    return (-join $chars) + 'aA7'
}

Write-Host 'Checking the Azure sign-in...'
$account = Invoke-Native 'az account show' { az account show --output json } | ConvertFrom-Json
Write-Host "Subscription: $($account.name) ($($account.id))"

Write-Host 'Registering resource providers (this can take a few minutes the first time)...'
foreach ($namespace in 'Microsoft.App', 'Microsoft.Sql', 'Microsoft.Consumption') {
    Invoke-Native "Registering $namespace" { az provider register --namespace $namespace --wait --output none } | Out-Null
}

Write-Host "Creating resource group $ResourceGroup in $Location..."
Invoke-Native 'az group create' { az group create --name $ResourceGroup --location $Location --output none } | Out-Null

Write-Host "Creating the monthly budget, emailing $BudgetEmail..."
az deployment group create --resource-group $ResourceGroup --template-file infra/budget.bicep `
    --parameters contactEmail=$BudgetEmail --output none
if ($LASTEXITCODE -ne 0) {
    Write-Warning 'The budget could not be created; some subscription types do not support budgets. Set one in the Azure portal under Cost Management.'
}

Write-Host 'Letting GitHub Actions sign in to Azure...'
$appName = 'rendivo-github-deploy'
$appId = Invoke-Native 'az ad app list' { az ad app list --display-name $appName --query '[0].appId' --output tsv }
if (-not $appId) {
    $appId = Invoke-Native 'az ad app create' { az ad app create --display-name $appName --query appId --output tsv }
}

$hasPrincipal = az ad sp show --id $appId --query id --output tsv 2>$null
if (-not $hasPrincipal) {
    Invoke-Native 'az ad sp create' { az ad sp create --id $appId --output none } | Out-Null
}

$subject = "repo:${Repository}:environment:production"
$credentials = Invoke-Native 'az ad app federated-credential list' {
    az ad app federated-credential list --id $appId --query "[?subject=='$subject'].name" --output tsv
}
if (-not $credentials) {
    $credentialFile = New-TemporaryFile
    @{
        name      = 'github-production'
        issuer    = 'https://token.actions.githubusercontent.com'
        subject   = $subject
        audiences = @('api://AzureADTokenExchange')
    } | ConvertTo-Json | Set-Content -Path $credentialFile -Encoding ascii
    Invoke-Native 'az ad app federated-credential create' {
        az ad app federated-credential create --id $appId --parameters "@$credentialFile" --output none
    } | Out-Null
    Remove-Item $credentialFile
}

# A new service principal can take a moment to be visible to role assignments.
$scope = "/subscriptions/$($account.id)/resourceGroups/$ResourceGroup"
for ($attempt = 1; $attempt -le 10; $attempt++) {
    az role assignment create --assignee $appId --role Contributor --scope $scope --output none 2>$null
    if ($LASTEXITCODE -eq 0) { break }
    if ($attempt -eq 10) { throw 'Assigning the Contributor role failed.' }
    Start-Sleep -Seconds 10
}

Write-Host "Storing the deployment settings in $Repository..."
$existing = Invoke-Native 'gh secret list' { gh secret list --repo $Repository --json name --jq '.[].name' }

function Set-RepositorySecret([string] $Name, [string] $Value, [switch] $Generated) {
    if ($Generated -and -not $RotateSecrets -and ($existing -contains $Name)) {
        Write-Host "  $Name exists; kept."
        return
    }
    Invoke-Native "Setting $Name" { gh secret set $Name --repo $Repository --body $Value } | Out-Null
    Write-Host "  $Name set."
}

Set-RepositorySecret 'AZURE_CLIENT_ID' $appId
Set-RepositorySecret 'AZURE_TENANT_ID' $account.tenantId
Set-RepositorySecret 'AZURE_SUBSCRIPTION_ID' $account.id
Set-RepositorySecret 'SQL_ADMIN_PASSWORD' (New-SqlPassword) -Generated
Set-RepositorySecret 'JWT_SIGNING_KEY' ([Convert]::ToBase64String((New-RandomBytes 48))) -Generated
Set-RepositorySecret 'OUTBOX_PAYLOAD_KEY' ([Convert]::ToBase64String((New-RandomBytes 32))) -Generated
Set-RepositorySecret 'PAYMENTS_WEBHOOK_SECRET' ([Convert]::ToBase64String((New-RandomBytes 48))) -Generated

# Setting this last turns the deploy workflow on.
Invoke-Native 'Setting AZURE_RESOURCE_GROUP' { gh variable set AZURE_RESOURCE_GROUP --repo $Repository --body $ResourceGroup } | Out-Null

Write-Host ''
Write-Host 'Done. Next: run the Deploy workflow (gh workflow run deploy.yml), then make the rendivo-api package public'
Write-Host 'once, so Azure can pull it: GitHub > your profile > Packages > rendivo-api > Package settings > Change visibility.'
