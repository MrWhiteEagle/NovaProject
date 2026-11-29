# NovaProject

> ⚠️ **Work in Progress** – This repository is under active development. Some features are partially stubbed or not yet implemented, but the core IPC plumbing and UI scaffolding are functional.

NovaProject is a cross‑platform desktop messaging client built with **Avalonia UI** and **.NET 10**. The architecture follows a *process‑isolated* model:

```
Client (UI) <─ NamedPipe ──> Daemon (BackgroundService)
          │                               │
          └────── WebSocket ─────────────┘
                      RelayServer
```

The Client and Daemon are separate OS processes that communicate over a local named pipe (`NovaApp_Pipe`). The Daemon forwards messages to the RelayServer via raw ASP.NET Core WebSockets (`ws://localhost:5050/ws`).

> **Why .NET 10?**  All projects target `net10.0` so they stay aligned with the installed SDK/runtime environment and can run on Windows, Linux, or macOS without any custom framework.

---

## Table of Contents

1. [Architecture Overview](#architecture-overview)
2. [Project Breakdown](#project-breakdown)
   * [NovaProject.Core](#novaprojectcore)
   * [NovaProject.Daemon](#novaprojectdaemon)
   * [NovaProject.RelayServer](#novaprojectrelayserver)
   * [NovaProject.Client](#novaprojectclient)
3. [IPC Protocol](#ipc-protocol)
4. [Message Routing & Persistence](#message-routing--persistence)
5. [Configuration & Flexibility](#configuration--flexibility)
6. [Concurrency & Lifecycle](#concurrency--lifecycle)
7. [Security & Key Management](#security--key-management)
8. [Error Handling & Recovery](#error-handling--recovery)
9. [Testing & CI](#testing--ci)
10. [Logging](#logging)
11. [Deployment & Packaging](#deployment--packaging)
12. [Build & Run](#build--run)
13. [Known Issues / TODOs](#known-issues---todos)
14. [Contribution Guidelines](#contribution-guidelines)
15. [License](#license)

---

## Architecture Overview

```mermaid
flowchart TD
    subgraph Client["Client (Avalonia UI)"]
        A1["MainWindow"] --> B1["ViewModels"]
        B1 --> C1["ChatService"]
        C1 --> D1["DaemonBridgeService"]
        D1 --> E1["NamedPipe: NovaApp_Pipe"]
    end

    subgraph Daemon["Daemon (BackgroundService)"]
        E2["NamedPipeServer"] --> F2["DaemonWorker"]
        F2 --> G2["UserVaultManager"]
        G2 --> H2["LocalVaultDataService"]
        F2 --> I2["ServerConnectionWorker"]
        I2 --> J2["RelayServer via WebSocket"]
    end

    subgraph RelayServer["Relay Server (ASP.NET Core)"]
        J3["WebSocket Endpoint /ws"] --> K3["ClientConnectionHandler"]
        K3 --> L3["RelaySessionRegistry"]
    end

    E1 -.->|IPC| E2
    J2 -.->|WSS| J3
```

* **Named Pipe** – JSON‑line messages (`DaemonServerRequest` ↔ `DaemonServerResponse`).
* **WebSocket** – Raw ASP.NET Core WebSockets with a 4‑stage handshake (`WireEnvelope`).
* **Persistence** – Master registry DB + per‑profile encrypted SQLite vaults (e_sqlcipher).

---

## Project Breakdown

### NovaProject.Core
A shared library that contains all contracts, domain models, and utilities used by both the Client and Daemon.

| Folder | Purpose |
|--------|---------|
| `Infrastructure/Daemon` | IPC DTOs (`DaemonServerRequest`, `DaemonServerResponse`) |
| `Infrastructure/Network/WireProtocol.cs` | WebSocket packet definitions (`WirePacketType`, `WireEnvelope`, etc.) |
| `Infrastructure/Data` | Domain entities (`MessageEntity`, `UserProfileMeta`, `LocalUid`, `MessageData`) |
| `Services` | Logging, notifications, global constants (`AppGlobalService`) |

> **Key Points**
> * All IPC contracts are JSON‑serializable.
> * `LocalUid` is the canonical identifier used for routing: `Name#Tag@Relay;`.

### NovaProject.Daemon
A headless .NET Worker Service that runs as a separate process.

| File | Responsibility |
|------|----------------|
| `Program.cs` | Host bootstrap, DB context registration. |
| `Services/DaemonWorker.cs` | Named pipe server loop, request dispatching, response queue. |
| `Services/UserProfileService.cs` | Profile registration/unlocking and integrity checks. |
| `Services/LocalVaultDataService.cs` | CRUD for messages & servers in the per‑profile vault DB. |
| `Infrastructure/DaemonIO/*.cs` | Request/response DTOs and enums. |
| `Services/Security/HashingService.cs` | Argon2 key derivation, authentication helpers. |
| `Services/Database/*DbContext.cs` | EF Core contexts for master registry & per‑profile vaults. |
| `Services/Network/ServerConnectionWorker.cs` | WebSocket client to the RelayServer. |

> **Concurrency** – The daemon accepts **one active NamedPipe connection at a time** (single‑desktop‑client model).  Supporting multiple clients would require independent pipe handlers and per‑client state.

### NovaProject.RelayServer
An ASP.NET Core minimal API that hosts a WebSocket endpoint (`/ws`) for message routing.

| File | Responsibility |
|------|----------------|
| `Program.cs` | WebApplication setup, `/ws` mapping. |
| `Security/ServerIdentityProvider.cs` | Loads/generates EC private key from `server_identity.pem`. |
| `Routing/ClientConnectionHandler.cs` | Handles the 4‑stage handshake and message routing. |
| `Routing/RelaySessionRegistry.cs` | In‑memory registry of connected clients (`username#tag`). |

> **Handshake** – Client → ServerHello → ServerProof → ClientAuthProof → ServerAuthAck. After authentication, clients send `DirectMessage` packets that the server forwards to the intended recipient or bounces back if offline.

### NovaProject.Client
Avalonia UI application following MVVM (CommunityToolkit.Mvvm).

| Folder | Purpose |
|--------|---------|
| `Services/DaemonBridgeService.cs` | Low‑level NamedPipe IPC, request queue, pipe lifecycle. |
| `Services/ChatService.cs` | High‑level messaging API consumed by ViewModels. |
| `CustomControls/` | Reusable UI components (`ChatBody`, `ChatInput`, `UserList`, etc.). |
| `ViewModels/` | MVVM logic for windows and controls. |

> **Startup** – The Client automatically launches the Daemon binary on first run, then connects over the named pipe.

---

## IPC Protocol
All messages are newline‑delimited JSON sent over the local Named Pipe (`NovaApp_Pipe`).  The payloads are defined in `NovaProject.Core.Infrastructure.Daemon`.

### Request (Client → Daemon)
```json
{
  "RequestType": "MessageOutbound",
  "RelayServer": "",
  "Payload": "{\"Message\":\"Hello!\",\"Sender\":{\"Name\":\"Alice\",\"Tag\":123,\"RelayAddress\":\"localhost:5050\"},\"Recipient\":{\"Name\":\"Bob\",\"Tag\":456,\"RelayAddress\":\"localhost:5050\"}}"
}
```

### Response (Daemon → Client)
```json
{
  "ResponseType": "MessageInbound",
  "Payload": "{\"Message\":\"Hello!\",\"Sender\":{\"Name\":\"Alice\",\"Tag\":123,\"RelayAddress\":\"localhost:5050\"},\"Recipient\":{\"Name\":\"Bob\",\"Tag\":456,\"RelayAddress\":\"localhost:5050\"}}"
}
```

| Request | Handler | Response |
|---------|---------|----------|
| `Ping` | `RespondToPingRequest` | `PingSuccess` (current time) |
| `LoadServerList` | `RespondToServerListRequest` | `LoadServerList` (JSON list of `ServerData`) |
| `LoadLocalUserList` | `RespondToUserListRequest` | `LoadUserList` (JSON list of `User`) |
| `MessageOutbound` | `RespondToPrivateMessageOutgoing` | `MessageInbound` (debug echo – real relay is a stub) |

> **Note** – The current *bounce* logic simply echoes the message back to the UI for debugging.  Real forwarding will be handled by the RelayServer once fully wired.

---

## Message Routing & Persistence
1. **Routing Logic** – When a `DirectMessage` arrives at the RelayServer, it parses the `LocalUid` (`name#tag@server`) and looks up an active session in `RelaySessionRegistry`.  * If found, the message is forwarded to that client’s WebSocket.  * If not, the server bounces the message back to the sender.
2. **Persistence** – The Daemon stores messages per unlocked profile in a local SQLite vault encrypted with e_sqlcipher.  `LocalVaultDataService` exposes CRUD operations (`SaveMessage`, `GetReceivedMessages`, etc.).  Messages are queried by conversation ID (combination of sender/recipient UIDs).  No additional end‑to‑end encryption is implemented yet.
3. **Placeholder Data** – The UI uses static collections: `PlaceHolderData.PlaceholderUserData` (`SAMPLE_USER_001–010`) and `PlaceHolderData.PlaceHolderServerData` (`Example_Server_001–008`).  These are stubs until real data sources (e.g., a remote API) are integrated.

---

## Configuration & Flexibility
| Setting | Current Value | Notes |
|---------|---------------|-------|
| Named Pipe Name | `NovaApp_Pipe` | Hardcoded in both Client and Daemon. |
| Relay WebSocket URL | `ws://localhost:5050/ws` | Hardcoded; no external config file yet. |
| Logging | Console via `NovaLogger`; `appsettings.json` for log level | No file logging implemented. |

> **Future Work** – Introduce a configuration schema (JSON/YAML) to allow:
> * Multiple relay servers
> * Custom pipe names
> * TLS/SSL settings for WebSocket

---

## Concurrency & Lifecycle
* The Daemon accepts **one NamedPipe connection at a time**, matching the single‑desktop‑client model.  If you need multiple concurrent clients, you’ll have to add per‑client pipe handlers and isolate UI state.
* **Daemon lifecycle** – `DaemonWorker` inherits from `BackgroundService`.  * On client disconnect or crash, the pipe loop closes and resets to wait for a new connection.  * The Daemon keeps its active profile/vault state in memory; it does not reset on reconnect.
* If the Daemon process stops, the Client loses IPC until it restarts.

---

## Security & Key Management
* **Server Identity** – `ServerIdentityProvider` loads a private EC key from `server_identity.pem`.  The public key and fingerprint are exposed to clients during handshake.
* **Password Hashing** – Argon2id (`Konscious.Security.Cryptography.Argon2`) is used for deriving vault keys and verifying passwords.
* **Vault Encryption** – Each profile’s SQLite database is encrypted with e_sqlcipher using a derived hex key.
* **Key Rotation / OS‑Level Secrets** – Not yet implemented; future work will include automatic rotation and secure storage (e.g., Windows Credential Manager, macOS Keychain).

---

## Error Handling & Recovery
| Condition | Daemon Action | Client Reaction |
|-----------|---------------|-----------------|
| `AuthFailed` or `VaultTamper` | Log failure, send `DaemonResponseType` over pipe | UI shows error dialog; does not auto‑wipe data |
| Pipe disconnect | Loop to accept new connection | Client attempts reconnect after a short back‑off |
| Relay message delivery failure | Bounce back to sender (debug echo) | UI receives inbound message |

> **Note** – Full lock/recovery flows are not yet fleshed out.

---

## Testing & CI
* No unit or integration tests exist at the moment.  Manual testing is performed by running the Client, Daemon, and RelayServer locally and verifying:
  * Named pipe handshake
  * WebSocket handshake
  * Message bounce flow (client → daemon → relay → client)
* **Future Plan** – Add:
  * Core library unit tests (model validation, encryption helpers)
  * Integration tests for IPC (using `NamedPipeServerStream` mocks)
  * CI pipeline with GitHub Actions

---

## Logging
* `NovaLogger` writes to the console (`stdout`) using `[?]`, `[!]`, and `[!!!]` prefixes.  A `WriteLogFile()` method is declared but not yet implemented.  Future work: persist logs to disk (e.g., `%LOCALAPPDATA%/NovaApp/logs/*.log`).

---

## Deployment & Packaging
* Currently, there are **no installers, Dockerfiles, or CI/CD pipelines**.  Local development runs directly from the IDE (`dotnet run`).  Future deployment strategy:
  * `dotnet publish -c Release -r linux-x64 --self-contained true`
  * Package as a system service (systemd on Linux, Windows Service)
  * Docker container for the RelayServer

---

## Build & Run
> **Prerequisites** – [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

```bash
# 1. Restore all dependencies
dotnet restore

# 2. Build the Daemon first (Client copies it automatically)
dotnet build NovaProject.Daemon/NovaProject.Daemon.csproj

# 3. Run the Client (it will spawn the Daemon on first start)
dotnet run --project NovaProject.Client/NovaProject.Client.csproj
```

> **Manual Startup** – If you prefer to run components separately:
>
> ```bash
> # Start RelayServer
> dotnet run --project NovaProject.RelayServer/NovaProject.RelayServer.csproj
>
> # Start Daemon (in a separate terminal)
> dotnet run --project NovaProject.Daemon/NovaProject.Daemon.csproj
>
> # Then start Client
> dotnet run --project NovaProject.Client/NovaProject.Client.csproj
> ```

---

## Known Issues / TODOs
| Area | Issue | Status |
|------|-------|--------|
| IPC | Only one NamedPipe client supported | 🚧 Add per‑client handlers |
| Relay | Message forwarding stubbed (bounce only) | 🚧 Implement real routing |
| Persistence | Vault write path implemented, but not wired to UI | 🚧 Wire `LocalVaultDataService` into `ChatService` |
| Security | No key rotation / OS secret storage | 🚧 Add secure key handling |
| Logging | File logging missing | 🚧 Implement `NovaLogger.WriteLogFile()` |
| Tests | None | 🚧 Add unit & integration tests |
| CI | No pipeline | 🚧 Create GitHub Actions workflow |

---

## Contribution Guidelines
1. **Fork** the repository and create a feature branch (`git checkout -b feat/your-feature`).  
2. Follow the existing code style (C# 12, .NET 10 conventions).  
3. Add unit tests for any new logic you introduce.  
4. Update documentation if you add or modify public APIs.  
5. Submit a pull request with clear description of changes and rationale.

---

## License
*To be added.*
