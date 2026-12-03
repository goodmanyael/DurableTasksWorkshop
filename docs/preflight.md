# Preflight: complete before class

The classroom defaults to local sample data and an offline scripted AI provider. You do not need an Azure subscription or paid model endpoint. Optional live AI uses your existing GitHub Copilot license.

## Prerequisites summary table

Install the required tools, open a **new PowerShell 7 terminal**, and run each verification command before class. Use an administrator terminal only when your installer requires it.

| Tool | Minimum version | Verify command | Install command (Windows / macOS) |
|---|---|---|---|
| .NET SDK | 10.0.403+ within 10.0.4xx (`global.json`) | `dotnet --version` | `winget install Microsoft.DotNet.SDK.10` / `brew install --cask dotnet-sdk@10` |
| Docker Desktop | Current supported release; Linux containers | `docker info` | `winget install Docker.DockerDesktop` / `brew install --cask docker` |
| Aspire CLI | Current stable, compatible with Aspire 13.6.5 AppHosts | `aspire --version`; `aspire doctor` | `iex "& { $(irm https://aspire.dev/install.ps1) }"` / `curl -sSL https://aspire.dev/install.sh \| bash` |
| Git | Current supported 2.x | `git --version` | `winget install Git.Git` / `brew install git` |
| GitHub CLI | Current supported 2.x | `gh version`; `gh auth status` | `winget install GitHub.cli` / `brew install gh` |
| PowerShell | 7+ | `pwsh --version` | `winget install Microsoft.PowerShell` / `brew install powershell` |
| GitHub Copilot CLI (optional live AI) | Current supported release | `copilot --version` | `winget install GitHub.Copilot` / `npm install -g @github/copilot` (requires Node.js) |
| Node.js (optional TypeScript preview) | 22.13+ | `node --version` | `winget install OpenJS.NodeJS.22` / `brew install node@22` |

### 1. Install and verify .NET 10 SDK

Run the .NET install command above, reopen the terminal, then run `dotnet --version` **from the checkout root**. It must select 10.0.403 or a newer 10.0.4xx patch, as required by `global.json`. `dotnet --list-sdks` lists installed SDKs if selection fails.

### 2. Install and start Docker Desktop

Run the Docker install command above and launch Docker Desktop. Complete its first-run setup (including WSL 2 on Windows when prompted), select **Linux containers**, and wait for the engine to start. Run `docker info`; it must report a reachable server with `OSType: linux`, not just a client version.

### 3. Install and verify Aspire CLI

Windows (PowerShell):

```powershell
iex "& { $(irm https://aspire.dev/install.ps1) }"
```

macOS / Linux:

```bash
curl -sSL https://aspire.dev/install.sh | bash
```

Alternatively, after installing .NET, use `dotnet tool install -g Aspire.Cli`. Use **one** installation method. Reopen the terminal so PATH changes apply, then run:

```powershell
aspire --version
aspire doctor
```

Resolve any SDK or container-engine errors before starting a lab. The CLI launches the repository's pinned Aspire AppHosts.

### 4. Install Git and GitHub CLI, authenticate, fork and clone

Windows:

```powershell
winget install Git.Git
winget install GitHub.cli
```

macOS: `brew install git gh`. Reopen the terminal, then:

```powershell
git --version
gh version
gh auth login
gh auth status
gh repo fork tamirdresher/DurableTasksWorkshop --clone
Set-Location DurableTasksWorkshop
```

Alternatively fork in the GitHub browser UI, copy **your fork's** clone URL, run `git clone <your-fork-url>`, then enter its directory.

### 5. Install and verify PowerShell 7

Run `winget install Microsoft.PowerShell` (Windows) or `brew install powershell` (macOS), then start `pwsh`. Run `pwsh --version` and use this shell for the workshop scripts; Windows PowerShell 5.1 is not supported.

### 6. Optional: install and authenticate GitHub Copilot CLI

For live LLM mode in Labs 4–5 and the completed sample, use your existing GitHub Copilot license. Install with `winget install GitHub.Copilot` on Windows, or `npm install -g @github/copilot` where Node.js is installed. Reopen the terminal, run `copilot --version`, then `gh auth status`. Launch `copilot` once and follow its sign-in flow if requested; GitHub CLI authentication alone does not guarantee Copilot entitlement or CLI sign-in. Organization policy must allow Copilot CLI.

Follow [Choose your AI provider](../README.md#choose-your-ai-provider-offline-scripted-or-github-copilot). No Foundry resource, API key or Azure subscription is required. Skip this installation entirely for offline scripted mode.

### 7. Optional: install Node.js for the TypeScript preview

Run `winget install OpenJS.NodeJS.22` (Windows) or `brew install node@22` (macOS). Follow Homebrew's PATH instructions if needed, reopen the terminal and run `node --version` (22.13+). This is not required for the .NET track, except when choosing npm to install Copilot CLI.

## Machine checklist

The [optional TypeScript track](../labs/typescript/README.md) needs Node 22.13+, one `npm ci` in its shared workspace and a TypeScript build. It is not a prerequisite for the .NET course.

- Use the SDK selected by `global.json` (.NET 10.0.403 or a compatible 10.0.4xx patch) and the pinned package versions in the [implementation guide](implementation.md).
- Have Git, PowerShell 7 (`pwsh`) and Docker running Linux containers for the local DTS emulator. The scripts use `Invoke-WebRequest -NoProxy` from PowerShell 7; Windows PowerShell 5.1 is not the supported script host. Ensure the container engine is running before class.
- Recommended: follow [Lab 1 step 1](../labs/lab-01-orchestration/README.md#1-lose-an-in-memory-order). Use the Aspire CLI (`aspire start --apphost <local-project> --isolated`) or launch that project in your IDE. The starter API supports the naive action; its durable endpoint returns package/bootstrap guidance until you complete Lab 1.
- Fork and clone your own copy using the GitHub CLI workflow above (or the browser and `git clone`).
- Run the restore, build and tests below, then test the naive action (or a durable order using Lab 1's solution). Preserve the starter without Durable Task packages for the hands-on installation exercise. If a prerequisite fails, bring its output to the instructor.
- Download the emulator image before class when permitted; your machine may require an approved container-image mirror.
- No port configuration is needed with Aspire. For manual startup, choose unused local ports. Do not stop another user's process to free a port.
- Aspire assigns private ports/hub/state. Manual defaults use 18080 for gRPC and 18082 for the dashboard; on a shared machine use [private settings](../labs/README.md#sharing-a-machine). Run integration checks with a separate hub/database, not your active lab's settings. Different IDs alone do not isolate workers on one queue.
- Allow the entire 180 minutes, including the break at minutes 75–85.

## Restore packages before class

At the repository root:

```powershell
dotnet restore DurableAgentsWorkshop.slnx --locked-mode
dotnet build DurableAgentsWorkshop.slnx --no-restore
dotnet test DurableAgentsWorkshop.slnx --no-restore
```

The AppHosts take Aspire's orchestrator and dashboard from pinned NuGet packages rather than from your installed Aspire CLI, so every machine runs the tested versions. Aspire reports that choice as warning ASPIRE010; `shared/Workshop.AppHost.props` turns it off and explains why.

Use your machine-approved NuGet sources; no repository-specific feed configuration is required. If restore fails, bring the error to the instructor rather than changing registries. Setup on an unaffiliated clean machine has not been verified. SDK and container-image access are separate prerequisites. No npm installation is needed for the offline core .NET labs.

Root restore prepares the AppHosts, solutions, Labs 2–5 and the Lab 1 starter's
web API dependencies. It does **not** add the Durable Task SDK to that starter.
Learners run two explicit `dotnet add` commands during Lab 1, then write its
local configuration/bootstrap.

## Keep these identities and state locations

| Value | Why you need it |
|---|---|
| Scheduler endpoint and task hub | The restarted worker/client must reconnect to the same execution history |
| Orchestration instance ID | Query and signal existing work instead of starting another workflow |
| Durable agent session ID | Continue the supported session rather than creating a replacement conversation |
| Business operation key | Deduplicate the same external effect after an uncertain result |
| Reservation/proposal IDs and deadlines | Inspect exactly what approval authorizes and when it expires |
| Inventory database/state path | Business state must survive the worker restart independently of process memory |

Use one private lab directory per learner and synthetic identifiers. Do not share stores between unrelated classroom runs. Follow the guide's reset instructions only after all of your own instances have finished; never erase state while demonstrating recovery.

## Pre-class pass criteria

You can restore/build, run tests, start the local scheduler and complete an order and scripted AI run. You can identify your worker before stopping it.

If setup is blocked, use the [instructor's alternatives](instructor.md#fallbacks-without-false-success): follow a partner's running instance or walk through the prepared code. Return to your own recovery run when setup is working.
