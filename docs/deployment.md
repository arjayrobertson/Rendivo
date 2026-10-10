# Deploying Rendivo to Azure

How the public demo runs, how to set it up once, and how to look after it. Why it's built this way is in the
[planning thread](planning/rendivo-planning-thread.md), decisions #103–#105.

- [1. What runs where](#1-what-runs-where)
- [2. One-time setup](#2-one-time-setup)
- [3. Deploying](#3-deploying)
- [4. Looking after it](#4-looking-after-it)
- [5. Taking it down](#5-taking-it-down)

---

## 1. What runs where

| Part | Where | Cost |
|---|---|---|
| The API | Azure Container Apps, consumption plan, scaling from 0 to 1 replica | Within the monthly free allowance |
| The database | Azure SQL Database free offer: serverless, 32 GB, paused rather than billed if the allowance runs out | Free |
| The image | GitHub Container Registry, `ghcr.io/arjayrobertson/rendivo-api` | Free for a public package |
| Logs | Streamed with the Azure CLI; no Log Analytics workspace, which bills for logs | Free |
| Emails | Optional: any SMTP service, such as Brevo's free plan. Without one, emails are only logged | Free tier |

Everything is in one resource group, `rendivo-rg`, described by [infra/main.bicep](../infra/main.bicep). A monthly
budget emails you as soon as anything is billed.

**What the free tiers mean for the demo:**

- When nobody has used it for a while, the API stops and the database pauses. The next request waits for both to
  start: from several seconds to about a minute. After that it's normal speed.
- Background work runs only while the API is up: emails that failed and are retried, reminders, expiring pending
  bookings, and deposit refunds wait for the next request to wake it. Nothing is lost; it's late.
- If the database's monthly allowance runs out, it pauses until the next month and the API reports itself unhealthy.

## 2. One-time setup

You need an Azure account, the Azure CLI (`az`), and the GitHub CLI (`gh`) signed in to the repository.

1. **Create an Azure account** at https://azure.microsoft.com/free. The card is for verification; the budget below
   warns you before anything is spent. After the free trial's first month, upgrade the subscription to pay-as-you-go
   when Azure asks, or it's disabled: the free offers used here continue on pay-as-you-go.
2. **Sign in**, from the repository root:

   ```powershell
   az login
   gh auth login      # if `gh auth status` says you aren't signed in
   ```

3. **Run the setup script** with the email address for budget alerts:

   ```powershell
   ./infra/setup.ps1 -BudgetEmail you@example.com
   ```

   It registers the resource providers, creates `rendivo-rg` in Southeast Asia and the budget, lets the repository's
   `production` environment sign in to Azure (as a Contributor on `rendivo-rg` only, with OpenID Connect, so no Azure
   password is stored), and stores generated secrets in the repository: `SQL_ADMIN_PASSWORD`, `JWT_SIGNING_KEY`,
   `OUTBOX_PAYLOAD_KEY`, and `PAYMENTS_WEBHOOK_SECRET`. Running it again keeps them; `-RotateSecrets` replaces them.

4. **Deploy once**, then **make the image public**, so Azure can pull it without a password:

   ```powershell
   gh workflow run deploy.yml
   ```

   The first run pushes the image and then fails to start the app, because the new package is private. On GitHub,
   open your profile, *Packages*, *rendivo-api*, *Package settings*, and change its visibility to public. Then run the
   workflow again. The run's summary shows the API's address.

5. **Optional: send real emails.** Guest booking needs the emailed code. With a [Brevo](https://www.brevo.com) account
   (free plan), verify a sender address, create an SMTP key, and set:

   ```powershell
   gh variable set SMTP_HOST --body smtp-relay.brevo.com
   gh variable set SMTP_USERNAME --body <your Brevo SMTP login>
   gh variable set EMAIL_FROM --body "Rendivo <your-verified-sender@example.com>"
   gh secret set SMTP_PASSWORD        # paste the SMTP key when asked
   ```

   The next deployment uses them.

## 3. Deploying

Every merge to `main` deploys once CI passes on it ([.github/workflows/deploy.yml](../.github/workflows/deploy.yml)).
To deploy without a merge, run `gh workflow run deploy.yml`.

A deployment:

1. builds the image and pushes it as `:<commit>` and `:latest`;
2. applies [infra/main.bicep](../infra/main.bicep) with the new image, which creates a new revision of the app;
3. opens the database to the runner's address, applies the EF Core migrations with a migrations bundle, and closes it
   again (decision #32: migrations are a deployment step outside Development);
4. waits for `/health/ready`. The new revision takes traffic once it's ready, which needs the migrations.

## 4. Looking after it

```powershell
# The API's address
az containerapp show -g rendivo-rg -n rendivo-api --query properties.configuration.ingress.fqdn -o tsv

# Its logs, as they happen
az containerapp logs show -g rendivo-rg -n rendivo-api --follow

# Its revisions, and going back to an earlier image
az containerapp revision list -g rendivo-rg -n rendivo-api -o table
az containerapp update -g rendivo-rg -n rendivo-api --image ghcr.io/arjayrobertson/rendivo-api:<earlier commit>

# What it costs so far this month (should stay 0)
az consumption usage list --query "[].{name:instanceName, cost:pretaxCost}" -o table
```

The API's settings are the environment variables in [infra/main.bicep](../infra/main.bicep); every setting it reads is
in [the specification's § 9.2](specification.md#92-configuration). Behind Azure's ingress,
`ForwardedHeaders:Enabled` is on, so rate limits count per visitor rather than per proxy.

To send its traces, metrics, and logs to a collector (OBS-001), add `OTEL_EXPORTER_OTLP_ENDPOINT` to the app's
environment variables in the template.

## 5. Taking it down

```powershell
az group delete --name rendivo-rg
```

This deletes the app, the database, and its data. The budget, the GitHub settings, and the `rendivo-github-deploy`
app registration remain; delete the registration with `az ad app delete --id <AZURE_CLIENT_ID>` if you're done.
