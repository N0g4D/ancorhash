# Deploying the Ancorhash API to Azure

[`main.bicep`](main.bicep) creates what the API needs in Azure: a Function
App on the Flex Consumption plan, .NET 10 on the isolated worker, with one
instance at most, and what stands around it. It does not create the Key
Vault and the relayer key: they exist already, and the template only refers
to them. A new key, or a new version of it, would be a new relayer address.

This guide follows the order in which a person does things: Cloudflare, the
API key, the secrets, the template, the code, Vercel, the checks, the budget.
No command here shows a secret, and none writes one in the command line or
in the history of the shell.

## What the template creates

| Resource | What for |
|---|---|
| A storage account, with shared keys off, and a container | The storage of the Functions host, and the package of the code |
| A Log Analytics workspace with a daily cap, and Application Insights on it | The logs of the host and of the worker |
| A user-assigned managed identity, with six role assignments | The app reaches its storage and the vault with it, with no key or connection string |
| A Flex Consumption plan (`FC1`) and the Function App | `dotnet-isolated` 10.0, 2,048 MB, `maximumInstanceCount` 1, HTTPS only, CORS for the origins of the site |
| The app settings | The storage and Application Insights connections, the identity, the vault, the registry, the relayer key, Sepolia, and the header with the caller's address. None of them is a secret |

The identity has four roles on its own storage account, the ones of
[Microsoft's quickstart](https://learn.microsoft.com/azure/azure-functions/functions-create-first-function-bicep)
for this plan, and two on the vault, and no others: **Key Vault Secrets
User** on the vault, to load its secrets as configuration, and **Key Vault
Crypto User** on the relayer key alone, to read its public key and sign.

One instance at most is a decision, not a default: the rate limits, the
memory of pending transactions and the lock on the relayer's nonce live in
the memory of one instance, and one instance is also a ceiling on the cost.
If a deployment refuses `maximumInstanceCount` 1, stop there: with more
instances those limits must be thought again.

One app setting is about the plan itself: `Demo__ClientAddressHeader`, with
the value `CLIENT-IP`. The API trusts no header for the caller's address
unless this setting names one, and on this plan it needs one: the address of
the connection is `127.0.0.1` for every caller, and the platform writes the
caller's address in `CLIENT-IP`. Check 4 of step 7 verifies it, after every
deployment.

## Before you start

You need the Azure CLI (2.60.0 or later), which installs Bicep the first
time it compiles a template, the .NET 10 SDK, Azure Functions Core Tools
version 4 and `openssl`. Foundry's `cast` is handy for the relayer's balance.

The commands below use these variables:

```bash
RG=<resource group>
VAULT=<key vault>
APP=<name of the function app>   # its host name is $APP.azurewebsites.net: it must be free in all of Azure
```

**The vault and the relayer key.** The
[README of the repository](../README.md#relayer-key-in-azure-key-vault) says
how to create them. The template looks for the vault by name in the resource
group of the deployment, and assigns roles on it, so two things must hold:
the vault is in that resource group, and it uses the Azure RBAC permission
model, not access policies. Check both, and take the region from there:

```bash
az keyvault show --name "$VAULT" \
  --query "{resourceGroup:resourceGroup, location:location, rbac:properties.enableRbacAuthorization}" \
  --output table
az keyvault key show --vault-name "$VAULT" --name ancorhash-relayer --query "key.{keyType:kty, curve:crv}" --output table

LOCATION=$(az keyvault show --name "$VAULT" --query location --output tsv)
```

`rbac` must be `True`, and the curve `P-256K`. The API goes in the region of
the vault, which may not be the region of the resource group: that is why
`location` is a parameter with no default. It must be a region where the
plan is available: `az functionapp list-flexconsumption-locations` lists
them.

**Your own roles.** Three things need three permissions:

- creating the resources: **Contributor** on the resource group;
- assigning the six roles: `Microsoft.Authorization/roleAssignments/write`,
  which Contributor does not have. **Owner**, **User Access Administrator**
  or **Role Based Access Control Administrator** on the resource group have
  it;
- writing the secrets: **Key Vault Secrets Officer** on the vault. Being
  Owner of the subscription is not enough: with the RBAC model, reading and
  writing secrets takes a role of its own.

```bash
ME=$(az ad signed-in-user show --query id --output tsv)

# What you have, and where.
az role assignment list --assignee "$ME" --all \
  --query "[].{role:roleDefinitionName, scope:scope}" --output table

# What you need to write the secrets, if it is not in the list.
az role assignment create --role "Key Vault Secrets Officer" \
  --assignee-object-id "$ME" --assignee-principal-type User \
  --scope "$(az keyvault show --name "$VAULT" --query id --output tsv)"
```

A new role assignment can take a few minutes to be honoured.

The deployment registers by itself the resource providers of the template
that the subscription does not have yet, such as
`Microsoft.ManagedIdentity`. That takes the permission to register a
provider, which Contributor and Owner have.

## 1. Cloudflare: a Turnstile widget

In the Cloudflare dashboard, create a Turnstile widget for the host name of
the site, such as `ancorhash.io`. A host name also covers its subdomains, so
`www.ancorhash.io` needs no entry of its own. The widget has two keys:

- the **site key** is public, and goes to Vercel (step 6);
- the **secret key** goes to the vault (step 3), and nowhere else.

The keys that Cloudflare publishes for tests are not for a deployed API: a
real secret key refuses their token.

## 2. An API key for the deployed API

The integrations send a key in the `X-Api-Key` header, and the API keeps
only its SHA-256: [API keys](../README.md#api-keys), in the README, has the
details. This makes a new key without ever writing it on the screen: the
key goes to the clipboard, and its hash stays in a variable for the next
step.

```bash
API_KEY="ahk_$(openssl rand -hex 32)"
API_KEY_HASH=$(printf '%s' "$API_KEY" | openssl dgst -sha256 -r | cut -d' ' -f1)

printf '%s' "$API_KEY" | pbcopy   # macOS. On Linux: xclip -selection clipboard, or wl-copy
unset API_KEY
```

Paste the key into a password manager now, then empty the clipboard
(`pbcopy < /dev/null`). The hash is not a secret in itself, and it is all
the API will ever know of the key.

## 3. The three secrets

The secrets of the app are secrets of the vault, which the API loads as
configuration at startup. There are three, and the vault holds nothing
else: the app reads every secret in it.

| Secret | What |
|---|---|
| `Api--KeyHashes` | The SHA-256 of each API key, separated by commas |
| `Turnstile--SecretKey` | The secret key of the widget of step 1 |
| `Blockchain--Networks--11155111--RpcUrl` | The URL of a Sepolia node, which carries the key of the provider |

`az keyvault secret set` prints the value it has just stored, unless its
output is turned off, and a value passed with `--value` ends up in the
history of the shell. So the value comes from standard input, through
`--file /dev/stdin`, and the output is `none`:

```bash
# Asks for a value without showing it, and stores it as the secret $1.
set_secret() {
  printf '%s: ' "$1" >&2
  IFS= read -rs value && echo >&2
  printf '%s' "$value" | az keyvault secret set --vault-name "$VAULT" --name "$1" \
    --file /dev/stdin --output none
  unset value
}

# The hash of step 2.
printf '%s' "$API_KEY_HASH" | az keyvault secret set --vault-name "$VAULT" --name Api--KeyHashes \
  --file /dev/stdin --output none

# Paste each value when asked: nothing appears as you paste.
set_secret Turnstile--SecretKey
set_secret Blockchain--Networks--11155111--RpcUrl
```

Setting `Api--KeyHashes` replaces what it held. To keep an older key valid,
put both hashes in the value, separated by a comma, as the README says.

Check the names, never the values:

```bash
az keyvault secret list --vault-name "$VAULT" --query "[].name" --output tsv
```

The list must be those three names. In particular there must be no
`Evm--RelayerPrivateKey`: the relayer signs with the key in the vault, and
the API refuses to start in Azure with a raw key.

## 4. The template

| Parameter | What |
|---|---|
| `location` | The region of the vault |
| `functionAppName` | The name of the Function App |
| `keyVaultName` | The vault, in the resource group of the deployment |
| `siteOrigins` | The origins of the site that may call the API from a browser: a list |
| `relayerKeyName` | The relayer key. Default: `ancorhash-relayer` |
| `registryAddress` | `AncorhashRegistry`. Default: the registry on Ethereum Sepolia |
| `logsDailyCapGb` | The daily cap of the workspace, in GB. Default: `0.5` |

An origin is a scheme and a host, with no path and no slash at the end:
`https://ancorhash.io`. The browser sends the origin of the page as it is,
so `https://www.ancorhash.io` is another origin: list it only if the site
is also served from there, and not merely redirected.

Look at what the deployment would do, then do it. The what-if changes
nothing, and can take a few minutes:

```bash
az deployment group what-if --resource-group "$RG" --template-file infra/main.bicep \
  --parameters location="$LOCATION" functionAppName="$APP" keyVaultName="$VAULT" \
               siteOrigins='["https://ancorhash.io"]'

az deployment group create --resource-group "$RG" --name ancorhash-api --template-file infra/main.bicep \
  --parameters location="$LOCATION" functionAppName="$APP" keyVaultName="$VAULT" \
               siteOrigins='["https://ancorhash.io"]'
```

On a resource group that holds only the vault, the what-if lists fifteen
resources to create and leaves the vault as it is. The outputs are the host
name of the API and the principal id of its identity:

```bash
API_HOST=$(az deployment group show --resource-group "$RG" --name ancorhash-api \
  --query properties.outputs.functionAppHostName.value --output tsv)
PRINCIPAL=$(az deployment group show --resource-group "$RG" --name ancorhash-api \
  --query properties.outputs.identityPrincipalId.value --output tsv)
```

Deploying again is safe. It puts the app settings back to the ones of the
template: a setting added by hand goes away.

**A deployment that exists already** takes a change of the template in the
same way: the same what-if, the same `create`, then the code again (step 5)
and the checks (step 7). There the what-if lists most resources as modified
even when the template has not changed for them. It cannot read the app
settings that are there, so it shows every one as new, and it counts as
changes the values that are known only while deploying, such as the
principal of a role assignment, and properties that the template does not
set. What tells the two apart is the template: `git diff` on it shows what
the deployment will change.

## 5. The code

With Azure Functions Core Tools, from the folder of the API:

```bash
cd src/Ancorhash.Api
FUNCTIONS_WORKER_RUNTIME=dotnet-isolated func azure functionapp publish "$APP"
```

Core Tools reads the runtime from `local.settings.json` or from the
environment, so the variable makes the command work also where that file
does not exist. Never add `--publish-local-settings`: it would copy the
settings of your machine, secrets included, into the app settings.

With the Azure CLI instead, build the package and send it:

```bash
OUT=$(mktemp -d)
dotnet publish src/Ancorhash.Api --configuration Release --output "$OUT/api"
(cd "$OUT/api" && zip -q -r ../api.zip .)
az functionapp deployment source config-zip --resource-group "$RG" --name "$APP" --src "$OUT/api.zip"
```

Either way the package holds the build and no `local.settings.json`: the
SDK keeps that file out of a publish, and so does Core Tools. A deployment
always replaces the one before it. The app has five functions, and this
lists them:

```bash
az functionapp function list --resource-group "$RG" --name "$APP" --query "[].name" --output tsv
```

The API reads the secrets of the vault when it starts. After changing one,
restart it: `az functionapp restart --resource-group "$RG" --name "$APP"`.

## 6. Vercel

The [README of the web app](../src/Ancorhash.Web/README.md#on-vercel) has the
settings of the project. Its two variables take what the steps above
produced: `VITE_API_BASE_URL` is `https://` followed by the host name of
step 4, and `VITE_TURNSTILE_SITEKEY` is the site key of step 1.

Preview deployments of Vercel have other origins, which are neither among
`siteOrigins` nor among the host names of the widget. There the demo does
not work, and the page says that the API cannot be reached. The Verify page
works everywhere: it calls neither.

## 7. The checks

1. The demo lists its networks: the answer has Ethereum Sepolia.

   ```bash
   curl -sS "https://$API_HOST/api/v1/demo/chains"
   ```

   The first request after a quiet period waits for a cold start.

2. The API for integrations wants a key: HTTP 401 without one, and an
   answer with the key of step 2, read from the password manager without
   showing it and passed to `curl` on standard input.

   ```bash
   curl -sS -o /dev/null -w '%{http_code}\n' "https://$API_HOST/api/v1/chains"

   printf 'API key: ' && IFS= read -rs API_KEY && echo
   printf 'X-Api-Key: %s' "$API_KEY" | curl -sS -H @- "https://$API_HOST/api/v1/chains"
   unset API_KEY
   ```

3. From the site, a file goes through the demo, and its receipt passes both
   `/verify` and [`tools/verify_receipt.py`](../tools/verify_receipt.py).
   This is also the check that CORS and Turnstile are right.

4. The limit per address sees the caller's address. Six requests in a row,
   each with a different made-up `CLIENT-IP` and a different made-up
   `X-Forwarded-For`: the first five are HTTP 403, because the token is not
   one of Turnstile, and the sixth must be HTTP 429. None of them records
   anything.

   ```bash
   for i in 1 2 3 4 5 6; do
     curl -sS -o /dev/null -w '%{http_code}\n' -X POST "https://$API_HOST/api/v1/demo/notarize" \
       -H 'Content-Type: application/json' \
       -H "CLIENT-IP: 203.0.113.$i" -H "X-Forwarded-For: 198.51.100.$i" \
       -d '{"document_id":"demo","document_hash":"0x10fd2bb778aa0c869b203add42a3bec07e74e428153388b80db340a9df4744d1","chain_id":11155111,"turnstile_token":"none"}'
   done
   ```

   Then, in the Azure portal, open the Application Insights resource, go to
   Logs and run this query. Logs take a few minutes to arrive.

   ```kusto
   traces
   | where timestamp > ago(30m)
   | where message startswith "Rate limit superato" or message startswith "Demo:ClientAddressHeader"
   | project timestamp, message
   ```

   There must be one line, "Rate limit superato", and it must carry your own
   public address, the one that `curl -sS https://api.ipify.org` shows.
   Anything else means that the limit per address does not hold:

   - **The line carries `127.0.0.1`.** The API is counting on the address of
     the connection, which on this plan is the same for every caller. Either
     the setting is not there, or the code is not the one that reads it, or
     the platform is no longer writing the header: in that case each request
     also has a line that starts with `Demo:ClientAddressHeader`.
   - **The sixth answer is not 429, or a line carries a made-up value.** The
     header in the setting is one that the caller can write: it must not be
     used. Empty the setting, and find the header that the platform writes.

   This is what the platform did with the headers of a request on 11
   December 2026, for whoever deploys somewhere else and has to find out
   again:

   - `X-Forwarded-For` reaches the Functions host with the caller's address
     and port appended by the platform, after whatever the caller wrote. It
     does not reach the code: the host passes the request to the worker with
     the header rewritten to one value, the address of whoever connected to
     the host, and the worker consumes it. On this plan that is a local
     component of the platform, hence `127.0.0.1`.
   - `CLIENT-IP` is written by the platform, with the caller's address and
     port, and replaces what the caller sent: one value, two lines, a list,
     or the name in another case.
   - `CLIENT_IP`, with an underscore, `X-Client-IP`, `X-Real-IP`,
     `X-Azure-ClientIP`, `X-Azure-SocketIP`, `X-Forwarded-Client-Ip` and
     `True-Client-IP` reach the code as the caller wrote them.

   On another plan, or behind a proxy, do not take this for granted: leave
   `Demo__ClientAddressHeader` empty until this check, with a made-up value
   under the name of the header, shows that the caller cannot write it. The
   code of the diagnostic that logged all this was never merged: it is in
   the tag `diag-client-address`.

5. The app settings hold no secret, and the identity has the six roles of
   the template and no others: four on the storage account, Key Vault
   Secrets User on the vault, Key Vault Crypto User on the relayer key.

   ```bash
   az functionapp config appsettings list --resource-group "$RG" --name "$APP" --query "[].name" --output tsv
   az role assignment list --assignee "$PRINCIPAL" --all \
     --query "[].{role:roleDefinitionName, scope:scope}" --output table
   ```

6. The relayer's balance on Sepolia covers the demo. The README says
   [how to read the relayer's address](../README.md#relayer-key-in-azure-key-vault)
   from the key. One record takes about 128,000 gas, so it costs that many
   times the price of gas:

   ```bash
   RPC=https://ethereum-sepolia-rpc.publicnode.com
   cast balance <relayer address> --rpc-url "$RPC" --ether
   cast gas-price --rpc-url "$RPC"
   ```

   Without Foundry, the page of the address on `sepolia.etherscan.io` shows
   the same balance.

## 8. What it costs, and a budget alert

The prices below are list prices in US dollars for North Europe, read from
the [Azure Retail Prices API](https://learn.microsoft.com/rest/api/cost-management/retail-prices/azure-retail-prices)
on 10 December 2026. They change:
[the pricing page](https://azure.microsoft.com/pricing/details/functions/)
has today's.

**When idle**, close to nothing. The plan has no always ready instances and
scales to zero: with no requests there is no instance, and nothing to pay
for it. What remains is the storage of a package of a few megabytes, and
the logs already taken in.

**In use.** An instance is billed for the memory it has while it runs
functions: $0.000026 for each GB-second after the first 100,000 of the
month, and $0.40 for each million executions after the first 250,000. A
record that waits fifteen seconds for its block on an instance of 2 GB is
30 GB-seconds, so the free grant is about 3,300 such requests a month.

**Under abuse**, three things have a ceiling, and each has its own:

- **The relayer's funds.** Turnstile, the limit per address and the ceiling
  of the day (`Demo__MaxRequestsPerDay`, 500 by default) slow an abuse of
  the demo down. What it can spend in the end is what the relayer holds:
  its balance is the real ceiling. Keep there only a little test ETH, what
  a few days of the demo need, and top it up. Check 6 reads the balance.
- **Compute.** One instance at most, busy every second of a day, is
  172,800 GB-seconds: about $4.50 a day, and about $132 for a month of
  thirty days. Executions come on top, at the price above, for as many
  requests as one instance can answer.
- **Logs.** The workspace takes in $2.76 for each GB after the first 5 GB
  of the month. With the daily cap of 0.5 GB that is 15 GB a month at most,
  about $28. The cap is not exact: some data over it is still taken in,
  and billed. Past the cap there are no logs until the daily reset.

**A budget alert** tells you late, and stops nothing: cost data arrives
after 8 to 24 hours, and a budget is evaluated once a day. Set one all the
same, on the subscription. In the Azure portal: Cost Management, Budgets,
Add, with the subscription as the scope, a monthly amount, and an alert at
80% of it to your address.

The Azure CLI can make a budget with an alert only on a resource group, with
a command that is still in preview. This is the one of
[Microsoft's tutorial](https://learn.microsoft.com/azure/cost-management-billing/costs/tutorial-acm-create-budgets),
for the resource group of the API. It does not see what the rest of the
subscription spends:

```bash
az consumption budget create-with-rg --resource-group "$RG" --budget-name ancorhash \
  --amount 20 --category Cost --time-grain Monthly \
  --time-period '{"start-date":"<first day of this month, YYYY-MM-DD>","end-date":"<YYYY-MM-DD>"}' \
  --notifications '{"actual-80":{"enabled":"true","operator":"GreaterThanOrEqualTo","threshold":80.0,"contact-emails":["<your address>"],"contact-groups":[]}}'
```

## What the template does not do

- **It does not create the vault, the key or the secrets.** They come
  first, by hand, so that a deployment can never make a new relayer.
- **It leaves local authentication on in Application Insights**, unlike
  Microsoft's quickstart. The connection string in the app settings is then
  all that the host and the worker need, and the code does not change. The
  cost: whoever has the connection string can send telemetry to the
  resource, though not read it. Turning it off takes four things:
  `DisableLocalAuth: true` on the resource; the **Monitoring Metrics
  Publisher** role for the identity on the resource; for the host, the app
  setting `APPLICATIONINSIGHTS_AUTHENTICATION_STRING` with
  `Authorization=AAD;ClientId=<client id of the identity>`; and for the
  worker, a credential in the exporter (`options.Credential` in
  `UseAzureMonitorExporter`, in `src/Ancorhash.Api/Telemetry.cs`). Without
  the last one the logs of the worker are refused, and they are the ones
  that say why a request failed.
- **It puts nothing in front of the API**: no Front Door, no CDN, no
  proxy, no custom domain. The limit per address needs the caller's
  address, and behind a proxy `CLIENT-IP` would be the address of the
  proxy.
- **It does not publish the code** (step 5), and it sets no budget
  (step 8).
- **It does not close the storage account or the vault to the public
  network.** They are reached with identities and roles, not through a
  virtual network.

## When it does not start

The logs are in Application Insights: the log stream of Core Tools does not
work on this plan. In the portal, open the resource, go to Logs, and look
at the last half hour. The messages of the API are in Italian, and name the
setting to correct.

```kusto
union traces, exceptions
| where timestamp > ago(30m)
| order by timestamp desc
| project timestamp, itemType, message, outerMessage
```

- **The API refuses to start when its configuration is not complete**, and
  says which setting is missing. The usual causes: one of the three secrets
  is not in the vault; a secret was changed and the app was not restarted;
  the vault uses access policies, so the two roles count for nothing.
- **The identity cannot read the vault yet.** Right after the first
  deployment a role assignment may not be honoured for a few minutes. Wait,
  then restart the app.
- **`dotnet exited with code 150 (0x96)`.** The app is on an image without
  the .NET 10 runtime. It was a fault of the platform, on apps whose
  runtime version was changed from .NET 8: the change was saved, and the
  image stayed the old one
  ([issue 3351](https://github.com/Azure/azure-functions-dotnet-worker/issues/3351)
  of the .NET worker). Microsoft finished rolling out the fix in August
  2026, and the issue is closed. An app that this template creates has been
  on 10.0 from the start. If the error shows up all the same, add or change
  any app setting, which makes the platform choose the image again. A
  self-contained publish is not needed.
- **A timeout while the app starts.** On this plan the app has 30 seconds
  to start, and the limit cannot be changed. The API loads the secrets of
  the vault before anything else: a vault that does not answer shows up
  here.
- **The package.** In the portal, the Function App has a diagnostic for
  this plan: Diagnose and solve problems, then Flex Consumption Deployment.
- **The demo answers HTTP 403 from the real site.** The secret key in the
  vault is not the one of the widget whose site key the site uses, or the
  host name of the site is not among those of the widget.
- **The browser refuses the answer of the API.** The origin of the page is
  not among `siteOrigins`, character by character: the scheme, the host,
  and nothing after it.
- **An HTTP 500 on a request to record.** The response says nothing of the
  cause on purpose: the log has the exception. The usual ones are a relayer
  with no funds, a role missing on the relayer key, and a node that refuses
  the key in the RPC URL.
