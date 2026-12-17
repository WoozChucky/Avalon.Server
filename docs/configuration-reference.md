# Configuration Reference

This document covers all configuration keys for the Avalon server.

---

## Overview

Avalon uses strongly-typed configuration classes bound from `appsettings.json` (or environment variables / secrets manager in production). The world server reads them through `IOptions<T>`. The REST API runs as up to four services from one binary ([API services](api-services.md)), and a process binds only the sections of the services it runs (see [REST API Services](#rest-api-services)): identity binds `Application` once as `ApplicationConfig` and the worlds service as `WorldsConfig`, each registering the parts as plain singletons, the shared hosting reads the token validation and forwarded-headers settings directly, and only the rows below marked `IOptions<T>` go through the options system there. The classes live next to the code that reads them: `src/Shared/Avalon.Configuration` holds the database and hosting ones, and the rest sit in their host or library project.

---

## Configuration Classes

Hosts: **API** is `Avalon.Api`, with the API services that read the class in parentheses; **World** is the world server.

| Class                       | Namespace                          | Bound from | Hosts | Validated |
|-----------------------------|------------------------------------|------------|-------|-----------|
| `DatabaseConfiguration`     | `Avalon.Configuration`             | `Database` (`Database:Auth`, `Database:Characters`, `Database:World`, each with a `ConnectionString`) | API, World | At startup by `DatabaseConnectionsValidation`: World needs all three, the API `Database:Auth` only. See [Startup Validation](#startup-validation) |
| _(no class)_                | `Avalon.Api.Hosting`               | `Application:Services`, read by `ApiServiceSelection` | API (every process) | When the host is built: an empty list or an unknown name stops it. See [REST API Services](#rest-api-services) |
| _(no class)_                | `Avalon.Api.Hosting`               | `Application:Startup:AuthSchemaWaitSeconds`, read by `AuthSchemaGate` | API (every process; only one without identity waits) | At startup: anything but a whole number of at least 1 stops it |
| _(no class)_                | `Avalon.Api.Hosting.Worlds`        | `Database:Worlds:<id>:World` and `Database:Worlds:<id>:Characters`, read by `WorldDatabaseSettings` for the parts a process reads | API (worlds both, identity Characters) | By hand in `ApiStartup`, right after the options. See [REST API Worlds](#rest-api-worlds) |
| `CacheConfiguration`        | `Avalon.Infrastructure.Configuration` | `Cache` (World); `Application:Cache` (API) | API (identity, worlds, commerce), World | `ValidateOnStart` (`Host` required) in the API and world hosts; in the API only in a process whose services need Redis |
| `HostingConfiguration`      | `Avalon.Configuration`             | `Hosting` (with `Hosting:ProxyProtocol` and `Hosting:Telemetry`). `Hosting:Telemetry:NoSpanPacketTypes` lists the packet types, by `NetworkPacketType` name, whose handlers open no span and no log scope (their duration and errors are still recorded); default `CMSG_PLAYER_INPUT`, `CMSG_PONG`, and a configured list replaces it. The default types' handlers write `{ConnectionId}` and `{PacketType}` into their own lines (`HighRatePacketLog`); a type added to the list loses its handlers' log scope with nothing in its place. See [instrumentation](instrumentation.md#packet-handlers) | World | `ValidateOnStart` on its own properties. The nested `ProxyProtocol` is not annotation-checked: a trusted network that is not valid CIDR throws when the TCP server is built; a `NoSpanPacketTypes` entry that is not an exact `NetworkPacketType` name throws when the server is built |
| `WorldHostingSecurity`      | `Avalon.World.GameAuth`            | `Hosting:Security` | World | `ValidateOnStart` (`CertificatePath` and `KeyPath` required: the world's TLS leaf and its private key, PEM, issued by the Avalon CA; `CaCertificatePath` required: the Avalon CA, PEM. All three are loaded before it listens and reloaded when the files change) |
| `GameAdmissionOptions`      | `Avalon.World.GameAuth`            | `World:Admission` (`ApiUrl`, `ServerId`, `ClientCertificatePath`, `ClientKeyPath`; `WorldId` from `Game:WorldId`) | World | `ValidateOnStart`: a fixed HTTPS origin, a server id and the workload client certificate with its key (PEM, issued by the Avalon CA; the API's certificate is checked against the CA in `Hosting:Security:CaCertificatePath`). See [game server admission](steam-authentication-workloads.md#world-transport-and-coordinated-protocol-cutover) |
| `AdmissionSourceOptions`    | `Avalon.World.GameAuth`            | `World:Admission` (`MaxInFlightPerSource`, `MaxInFlightPerIPv6Block`, `MaxPerSourcePerMinute`, `MaxPerIPv6BlockPerMinute`, `ExemptSources`), the per-source budget on admissions (#1052) | World | `ValidateOnStart`: the caps 1 to 128, the rates 1 to 60,000 and 240,000, each IPv6 block limit at least the source's; each exempt entry by `AdmissionSourceValidation`. See [World Admission Budget](#world-admission-budget) |
| `GameConfiguration`         | `Avalon.World.Configuration`       | `Game` | World | `ValidateOnStart` (`WorldId` also required by a post-configure step) |
| `ScriptHotReloadOptions`    | `Avalon.World.Scripts.Abstractions` | `Scripts:HotReload` (`Enabled`, `Directory`) | World | Not validated; `Enabled` unset is filled in from the host environment. See [Script Hot Reload](#script-hot-reload-scripthotreloadoptions) |
| `RegenConfiguration`        | `Avalon.Combat`                    | `Regen` | World | `ValidateOnStart` (each key in its range). See [Regeneration and Ward](#regeneration-and-ward-regenconfiguration) |
| `WorldShutdownConfiguration` | `Avalon.World.Configuration`     | `World:Shutdown` | World | `ValidateOnStart` (both required; `DrainTime` 0 to 1 h, `SaveMargin` 21 s to 1 h). See [World Shutdown Drain](#world-shutdown-drain) |
| `TokenValidationConfig`     | `Avalon.Api.Hosting.Config`        | `Application:Authentication`: `SigningKey`, `SigningKeyId`, `ValidationKeys`, `Issuer`, `Audience`, `ValidateIssuer`, `ValidateAudience`, `ClockSkewInMinutes` | API (every service) | By hand while the host is built: the token keys (`JwtKeys.Create`, see [REST API JWT Signing Key](#rest-api-jwt-signing-key)) |
| `ApplicationConfig`         | `Avalon.Api.Identity.Config`       | `Application` | API (identity) | Not as a whole; its sections below |
| `AuthenticationConfig`      | `Avalon.Api.Identity.Config`       | `Application:Authentication`, all of it (it extends `TokenValidationConfig`) | API (identity) | By hand in `AddIdentity` (`IdentityServiceRegistration`): the login limits (`LoginLimitsValidation.Validate`), the account-creation cap and the email-change send caps |
| `ForwardedHeadersConfig`    | `Avalon.Api.Hosting.Config`        | `Application:ForwardedHeaders` | API (every service) | By hand in `AddApiHosting` (`ForwardedHeadersSetup.BuildOptions`) |
| `EmailConfig`               | `Avalon.Api.Identity.Config`       | `Application:Email` | API (identity) | By hand in `AddEmail` |
| `GameAuthConfig`            | `Avalon.Api.Identity.Config`       | `Application:GameAuth`: `HostKey` | API (identity) | Before the api serves (`IdentityStartupCheck`, `GameAuthHostKey`), see [REST API JWT Signing Key](#rest-api-jwt-signing-key) |
| `RateLimitingConfig`        | `Avalon.Api.Hosting.Config`        | `Application:RateLimiting`, as `IOptions<RateLimitingConfig>` only | API (every service) | `ValidateOnStart` (each limit at least 1; each `ExemptSources` entry by `ExemptSourcesValidation`, see [Exempt sources](#exempt-sources)) |
| `GameWorkloadConfiguration` | `Avalon.Configuration`             | `Application:GameWorkloads` (`Servers`, `MinClientVersion`), as `IOptions<GameWorkloadConfiguration>` | API (identity) | `Servers` while the host is built (`ConfigureGameWorkloadListener`) and on start; `MinClientVersion` `ValidateOnStart` (three whole numbers). See [REST API Game Client Version](#rest-api-game-client-version) and [game server admission](steam-authentication-workloads.md#deployment-bindings) |
| `LoadTestOptions`           | `Avalon.Api.Identity.LoadTest`     | `Application:LoadTest`, as `IOptions<LoadTestOptions>` | API (identity) | `ValidateOnStart` (`MaxAccounts` at least 1). See [REST API Load-Test Accounts](#rest-api-load-test-accounts) |
| `MapAssetConfig`            | `Avalon.Api.Worlds.Config`         | `Application:MapAssets`, as `IOptions<MapAssetConfig>` | API (worlds) | Not validated |
| `NotificationConfig`        | `Avalon.Api.Identity.Config`       | `Application:Notification` | API (identity) | Not validated |
| `EnvironmentConfig`         | `Avalon.Api.Hosting.Config`        | `Application:Environment` | API (identity) | Not validated |
| `WorldsConfig`              | `Avalon.Api.Worlds.Config`         | `Application`: `PublicWorldId`, `PublicPopulationReference`, `PublicSiteUrl`, `Balance` | API (worlds) | `PublicSiteUrl` by hand (`PublicSiteSettings.Create`); `PublicPopulationReference` > 0 by hand in `AddWorlds`; see [REST API Worlds](#rest-api-worlds) |
| `PreviewConfiguration`      | `Avalon.Api.Worlds.Previews`       | `Application:Previews`, as `IOptions<PreviewConfiguration>` | API (worlds) | Not validated; a bad colour only leaves `theme-color` out |
| `DistributionConfiguration` | `Avalon.Api.Distribution`          | `Application:Distribution` | API (distribution) | Not validated; left incomplete, the `/client` endpoints answer 503 |
| `BalanceConfiguration`      | `Avalon.Api.Worlds.Balance`        | `Application:Balance` | API (worlds) | Not validated; left incomplete, the admin `/balance` endpoints answer 503 |
| `TemplateEditingOptions`    | `Avalon.Api.Worlds.Templates`      | `Application:Templates` | API (worlds) | `ValidateOnStart` (`ReloadTimeout` greater than zero). See `Application:Templates` below |
| `CommerceConfiguration`     | `Avalon.Api.Commerce`              | `Application:Commerce`, as `IOptions<CommerceConfiguration>` | API (commerce) | `ValidateOnStart` (`CommerceOptionsValidator`, only while `Enabled`). See [Commerce](commerce-configuration.md) |
| `BalanceServiceOptions`     | `Avalon.Balance.Service`           | `Balance` | Balance service | `ValidateOnStart` (`SharedSecret` required, 32 characters or more). See [Balance Service](#balance-service) |

The API's `Cache` settings are therefore under `Application:Cache` (`Application__Cache__Host`), not `Cache`,
while its database settings are under the top-level `Database`, as on the servers.

---

## Hosting Configuration (`HostingConfiguration`)

Section in `appsettings.json`: `"Hosting"` (world server)

| Key                     | Type   | Default  | Description                                             |
|-------------------------|--------|----------|---------------------------------------------------------|
| `Host`                  | string | `"0.0.0.0"` | Bind address                                         |
| `Port`                  | int    | `21001`  | TCP listen port (the world server's `appsettings.json` sets 21001; unset is 0). 0 binds a free port, which `ServerBase.BoundEndPoint` and the "Listening for connections on" log report (#841); tests use it |
| `PacketReaderBufferSize`| int    | `4096`   | Internal read-buffer size in bytes for `PacketReader`   |
| `MaxInboundFrameSize` | int | `16384` | The most bytes a frame a peer sends may declare after its length prefix (header and payload). One that declares more, or has a malformed length, is never buffered: the connection is closed without a notice, counted in `network.in.frame_kicks`. Applies before admission as after; frames the servers send are not limited by it. The largest frame a client sends is about 570 bytes ([packet protocol](networking-packet-protocol.md#the-inbound-frame-length-limit)) |
| `InboundFrameTimeoutSeconds` | int | `10` | Seconds a peer has to complete a frame once its first byte has arrived (#938). One still incomplete then (a peer that stopped mid-frame, or trickles it a byte at a time) closes the connection without a notice: one Warning and one count in `network.in.protocol_kicks`, `reason` `frame_timeout`. The wait between frames is not timed. Applies before admission as after ([packet protocol](networking-packet-protocol.md#the-inbound-frame-deadline)) |
| `TcpKeepAliveTimeSeconds` | int | `60` | TCP keepalive on every accepted socket (#571): idle seconds before the first probe |
| `TcpKeepAliveIntervalSeconds` | int | `10` | Seconds between unanswered keepalive probes |
| `TcpKeepAliveRetryCount` | int | `3` | Unanswered probes before the OS closes the connection. With the defaults a half-open connection (the peer gone without a FIN or RST) closes within about 90 s |

```json
"Hosting": {
  "Host": "0.0.0.0",
  "Port": 21001,
  "PacketReaderBufferSize": 4096,
  "Security": {
    "CertificatePath": "<path-to-world-tls.crt>",
    "KeyPath": "<path-to-world-tls.key>",
    "CaCertificatePath": "<path-to-avalon-ca.crt>"
  }
}
```

**Validation rules:**
- `PacketReaderBufferSize`: minimum `512`, maximum `65535`.
- `MaxInboundFrameSize`: minimum `1024`, maximum `16777216`. It may be below `PacketReaderBufferSize`, which is only the read buffer's first size.
- `InboundFrameTimeoutSeconds`: minimum `1`, maximum `300`, checked at startup. There is no value that turns it off: the largest frame a client sends is under a kilobyte.
- `TcpKeepAliveTimeSeconds`, `TcpKeepAliveIntervalSeconds`: minimum `1`, maximum `32767`; `TcpKeepAliveRetryCount`: minimum `1`, maximum `127`. Checked at startup, which names the setting. An option the platform cannot set is skipped with one Warning, and the connection is still served.
- Keepalive covers the TCP connection the server accepted. Behind a proxy that terminates TCP it covers only the proxy-to-server leg; the client-to-proxy leg needs the proxy's own keepalive or idle timeout.
- `Security:CertificatePath`, `Security:KeyPath`, `Security:CaCertificatePath`: required on the world server
  (its PEM TLS leaf, the leaf's private key, and the Avalon CA the API's certificate is checked against). The leaf
  must be current. There is no password: the files are PEM, as a cert-manager `kubernetes.io/tls` Secret holds them.
  The files are reloaded when cert-manager renews them in place.

---

## Network Configuration (`NetworkConfiguration`)

Section in `appsettings.json`: `"Network"` (world server). Read once at startup (#875, #927).

| Key | Type | Default | Description |
|---|---|---|---|
| `SendThreads` | int | about half the processors, 1 to 8 | Dedicated send threads (`Network.Send.<i>`); each connection belongs to one for its life |
| `MaxPendingBytes` | int | `524288` (512 KiB) | Payload bytes one connection may hold, queued, framed ahead while a write is in flight, or being written; past it the connection is sent `SDisconnect(SlowConnection)` and closed. Nothing is ever dropped. It also sizes the burst buffer a stalled connection grows: framed, 512 KiB of small payloads is up to 1 MiB of buffer plain and 2 MiB sealed, given back once the connection has gone 30 s without filling a quarter of it (#883) |
| `MaxWriteStall` | TimeSpan | `00:00:10` | How long one write may stay pending; past it the connection is closed without a notice |
| `MaxReceiveQueueDepth` | int | `2048` | Packets one connection may have received and waiting for the tick (#927). One that arrives with that many waiting is not queued and closes the connection without a notice, counted in `network.in.backlog_kicks`. About 34 seconds of one client's input at 60 a second, and about twice what a client's socket can hold back through a stalled path and deliver at once. Packets, not bytes; a packet dropped as it arrives is not counted ([packet handlers](packet-handlers.md)) |
| `PacketEncryption` | bool | `false` | Seal every gameplay payload with the session layer (AES-GCM) inside TLS. Off: TLS alone, and no key exchange: no key pair or session per connection, an empty public key in the admission reply, and a packet flagged `Encrypted` closes the connection (#878). Read at startup; each connection keeps the mode it was created and admitted under. Helm: `server.network.packetEncryption` |

**Validation rules:** `SendThreads` 1 to 64; `MaxPendingBytes` 65536 to 67108864; `MaxWriteStall` 1 s to 5 min; `MaxReceiveQueueDepth` 64 to 65536 (it cannot be switched off). Checked at startup, which names the setting. Only `PacketEncryption` is a Helm value; the others are set through the environment (`Network__MaxReceiveQueueDepth`).

---

## World Admission Budget

Section `World:Admission` (world server), beside the admission's own settings (`GameAdmissionOptions`), bound as
`AdmissionSourceOptions` (#1052). Read once at startup. One admission (`CMSG_GAME_ADMISSION`) past any of these limits
is answered `ServiceUnavailable` and closed at once, before its ticket is redeemed, and counted in
`world.admission.source_refusals` ([character login flow](character-login-flow.md#sgameadmissionpacket-refusals)).

| Key | Type | Default | Description |
|---|---|---|---|
| `MaxInFlightPerSource` | int | `16` | Admissions one source may have in flight, from the moment the world takes one to redeem until its redemption has ended, whatever the end. A client has at most one admission in flight, so the default leaves a household behind one address room to spare. Counted `reason` `in_flight`. Helm: `server.admission.maxInFlightPerSource` |
| `MaxInFlightPerIPv6Block` | int | `32` | Admissions one IPv6 /56 may have in flight, across all its /64 sources: a residential line is commonly given a /56, 256 /64s, and eight sources at the per-source cap would fill the 128-deep admission lane. Counted `reason` `in_flight`. IPv4 has no second level. Helm: `server.admission.maxInFlightPerIPv6Block` |
| `MaxPerSourcePerMinute` | int | `120` | Admissions one source may start a minute, whatever becomes of them (one the in-flight caps refuse spends from it too), with a burst of the whole minute's worth: 120 at once, then one every half second. Counted `reason` `rate`. Helm: `server.admission.maxPerSourcePerMinute` |
| `MaxPerIPv6BlockPerMinute` | int | `480` | Admissions one IPv6 /56 may start a minute, across all its /64 sources (four sources' worth): without it a /56 would get 256 sources' rate. Spent with the source's: when the /56 refuses, the source's spend is given back. Counted `reason` `rate`. IPv4 has no second level. Helm: `server.admission.maxPerIPv6BlockPerMinute` |
| `ExemptSources` | string[] | `[]` | Sources none of these limits count, for load machines: IP addresses or networks in CIDR form. Helm: `server.admission.exemptSources` |

A source is the client's address as the world resolves it: the peer's own, or the one a trusted proxy's PROXY v2
header names (`Hosting:ProxyProtocol`), so players behind Caddy are counted each at their own address. It is counted
as the login budgets count it: an IPv4 address, or an IPv6 /64, which one host is normally given whole. The source's
count and its /56's are taken together, and given back together: when the /56 refuses, the source's is given back at
once; so are their rates spent. A connection that closes before its redemption has ended keeps its slots until the redemption ends, since the
redemption still runs and still costs the identity service; the admission client's own timeout bounds it. The
in-flight caps count admissions in flight only: an admitted player holds no slot. Everything runs on the read loops
and the thread pool, never on the tick. The rate keeps one timestamp per source and per IPv6 /56, dropped once its budget is whole
again (swept once a minute); it holds at most 65,536 sources, and a source first seen while it is that full is not
rate-limited (the in-flight caps still hold), so a flood of new addresses can neither grow it without bound nor lock
new sources out.

**A PROXY-asserted address is only as trustworthy as the trusted-proxy path.** Every per-source limit, and every
exemption, believes the client address a trusted proxy's header names, and the world cannot tell a real proxy from
anything else that connects from a trusted address. Whatever can do that can name any client: claim an exempt
source, spend another source's budget, or rotate past the caps. On k3s, ServiceLB masquerades every forwarded
connection into the pod network, so the world trusts the pod network (`10.42.0.0/16` on the homelab), and three paths
must stay closed:
- the node's port, to all but the proxies: `service.loadBalancerSourceRanges` in the world chart (the homelab lists
  Caddy, and on world 4 the bot PC, which sends its own header). The chart refuses to render
  `server.proxyProtocol.enabled` on a LoadBalancer Service without it, and on any other type without
  `networkPolicy.enabled`;
- the Service's NodePort: kube-proxy forwards every node's NodePort to the pod with the source rewritten into the pod
  network, past `loadBalancerSourceRanges`, so any host that reaches a node could send its own header. The chart
  renders `allocateLoadBalancerNodePorts: false` on a LoadBalancer Service (ServiceLB forwards to the Service's
  cluster IP and port, and needs none). A node port already allocated is not freed by that: remove
  `spec.ports[].nodePort` from each existing Service once;
- the world pod, to every other pod: the world chart's `networkPolicy` (off by default), with `serviceLB` admitting
  only this Service's ServiceLB pods (in `kube-system`, labelled `svccontroller.k3s.cattle.io/svcname`). Those pods
  run on the pod network and masquerade what they forward, so the world sees their pod address as the peer: the
  address `trustedProxies` trusts. Other peers (an in-cluster proxy) go in `networkPolicy.gamePort`. Probes come
  from the node: k3s's policy controller admits a pod's own node; add the node's `ipBlock` where yours does not.
  What the policy does not close: processes on the world's node, and hostNetwork pods there, are always admitted and
  arrive from an address the world may trust; a cluster with no policy controller enforcing NetworkPolicy ignores the
  policy altogether; and ServiceLB pods outside `kube-system` (k3s `--servicelb-namespace`) do not match `serviceLB`,
  so every player is refused (it fails closed).

**Shared addresses share the budget.** Many players behind one IPv4 address (carrier-grade NAT, a LAN event, a
university) are one source: together they may have 16 admissions in flight and start 120 a minute. A normal
admission is over in well under a second, so this is reached only when many of them reconnect at once while
redemptions are slow, after a world or identity restart above all. Watch `world.admission.source_refusals` after
restarts: refusals from addresses that are not floods mean the defaults are too low for the players' networks, and
should be raised (or the address exempted, if it is known and trusted).

**Validation rules:** `MaxInFlightPerSource` 1 to 128, the admission lane's whole backlog
(`WorldDatabaseWork.AdmissionOutstandingLimit`), past which no source can go anyway: the budget cannot be switched
off. `MaxInFlightPerIPv6Block` 1 to 128, and at least `MaxInFlightPerSource` (startup names both). `MaxPerSourcePerMinute`
1 to 60,000. `MaxPerIPv6BlockPerMinute` 1 to 240,000, and at least `MaxPerSourcePerMinute`. Each `ExemptSources` entry is read as the REST API's [exempt sources](#exempt-sources) are, by the same
parser (`ExemptNetwork`), and startup refuses, naming the entry (`World:Admission:ExemptSources has ...`) and why, one
that does not read exactly as written, one wider than /24 (IPv4) or /64 (IPv6), one covering loopback, and one
overlapping a network `Hosting:ProxyProtocol:TrustedProxies` lists: a trusted proxy's connection that names no
client (a PROXY v2 LOCAL header) keeps the proxy's own address, so exempting the proxy would exempt each of those.
List each load machine on its own (`/32`): on the homelab, the load-test world exempts the bot PC, 10.10.1.21/32
([load testing](load-testing.md#before-a-run)), which it sees at that address through Caddy and when dialled directly.

---

## Cache Configuration (`CacheConfiguration`)

Section in `appsettings.json`: `"Cache"` (world server), `"Application:Cache"` (REST API)

| Key        | Type   | Description                           |
|------------|--------|---------------------------------------|
| `Host`     | string | Redis endpoint, e.g. `"localhost:6379"` |
| `Username` | string | Redis ACL user (#803). Left out, the connection signs in as the default user with `Password` alone |
| `Password` | string | Redis AUTH password (of `Username`, or of the default user) |

```json
"Cache": {
  "Host": "localhost:6379",
  "Password": "your-redis-password"
}
```

**Validation rules:**
- `Host`: required, checked at startup. `Username` and `Password` are optional.

With a `Username` the connection leaves out the client's own probes of the server (`CLUSTER`, `CONFIG`, `INFO` and the
tie-breaker key), which a restricted user may not run, and refuses admin commands; the world server names no
user and sign in as the default user. The users each REST API service signs in as are in
[Redis users per API service](redis-cache-keys.md#redis-users-per-api-service).

---

## World Configuration (`GameConfiguration`)

Section in `appsettings.json`: `"Game"` (World server only)

| Key                              | Type   | Default    | Description |
|----------------------------------|--------|------------|-------------|
| `WorldId`                        | ushort | —          | Identifies this world in the auth database and identity admission |
| `PlayerRadius`                   | float  | `2000`     | Currently unused by the simulation |
| `MaxCharactersPerAccount`        | ushort | `5`        | Rejects character creation beyond this count |
| `CharacterLoadTimeoutSeconds`    | int    | `15`       | How long a pending character select may wait before it is cancelled |
| `ScriptHotReloadIntervalSeconds` | int    | `5`        | Poll interval for `IScriptHotReloader`; with [script hot reload](#script-hot-reload-scripthotreloadoptions) off, every poll finds nothing |
| `ExperienceBandDecay`            | float  | `0.75`     | Experience multiplier per level the player is outside the map's level band. Range `0.01`–`1.0` |
| `CreatureLocomotion`             | enum   | `Waypoint` | `Waypoint` or `Crowd` — see below |
| `CrowdIncludesPlayers`           | bool   | `false`    | Registers players as crowd obstacles so creatures steer around them. Ignored under `Waypoint` |
| `CreatureAgentRadius`            | float  | `0.6`      | Separation radius in world units. Range `0.05`–`10.0` |
| `MeleeSlotCount`                 | int    | `6`        | Standing positions on the ring around a target. Range `1`–`16` |
| `MeleeSlotRadius`                | float  | `1.5`      | Ring radius. Range `0.5`–`20.0` |
| `MaxGold`                       | ulong  | `9999999999` | Most gold a character can hold; an addition past it is refused whole. Large enough that normal play never reaches it |
| `CharacterSaveInterval`          | TimeSpan | `00:05:00` | How often every in-world character is saved; first saves are staggered across one interval by character id. Range `00:00:10`–`01:00:00` |
| `PvpOffDelay`                    | TimeSpan | `00:05:00` | How long a PvP flag stays on after its owner asks to turn it off (#164). Any player-on-player hit restarts a running timer at this length, for both players. Range `00:00:01`–`01:00:00` |
| `InterestRadius`                 | float  | `50`       | Metres, on X/Z. A one-shot effect broadcast (hit, start/finish/interrupted cast, ability fired, attack swing, death, revive) goes only to connections whose character is within this distance of the effect or involved in it (#532), and a character, creature or projectile enters a client's view within it (#593), as does a drop on the ground (#1269). At least `1` and finite; startup refuses anything else |
| `InterestRemoveMargin`           | float  | `10`       | Metres added to `InterestRadius` before an object already in a client's view is removed from it (#593), so one standing near the edge does not flicker in and out. `0` or more and finite (`0` turns the margin off); startup refuses anything else |
| `MaxPartySize`                   | int    | `6`        | Most characters in one party; a party's instance also holds at most `min(this, the map's MaxPlayers)`. Range `2`–`40` |
| `AbandonedInstanceLifetimeMinutes` | int  | `15`       | Minutes an abandoned dungeon instance (a Normal map's, solo or a party's, that a player entered and that is now empty) lives: re-entry within it returns the same instance, and the per-tick expiry pass frees it once it has passed. `0` frees it on the next tick, so the next entry builds a new one (a load-test world). An instance nobody has entered yet keeps a fixed 15 minutes; towns never expire. `0` or more; startup refuses a negative value. Chart value `server.game.abandonedInstanceLifetimeMinutes`, rendered only when set ([instanced maps](instanced-maps.md#expiry-cleanup)) |
| `InstanceCreateCooldownSeconds`  | int    | `10`       | Seconds after a character opens a new instance at a portal (a private or a party one, #1104) before it may open another; a create inside it is refused `CreateOnCooldown`, with the time left as a system line once per window (a create refused again inside it gets the result alone). Counted from when the create is accepted, so a build that fails still costs it; entering a live instance, by default or by pick, is never held back. In memory only, per character: a new session starts without one. Range `0`–`3600`; `0` turns it off ([instanced maps](instanced-maps.md#entermaphandler-flow)) |
| `PlayerLimit`                    | int?   | none       | The world's own player limit for its backstop (#967): an admission over it plus the margin, from an account without the Admin flag, is refused `WorldFull` and its session ended. None (the default): no backstop. Set it to the same number as the world's stored limit (`PUT /world/{id}/player-limit`), which identity enforces; the two are set together ([setting a limit](world-player-limit.md#setting-a-limit)). Range `1`–`100000`; read at startup, logged at every start. Chart value `server.game.playerLimit`, rendered only when set; a change rolls the pod |
| `PlayerLimitMarginPercent`       | int    | `5`        | The backstop's margin over `PlayerLimit`, in percent of it; the margin is the larger of this and `PlayerLimitMarginMinimum` ([the backstop](world-player-limit.md#the-backstop)). Range `0`–`100`. Chart value `server.game.playerLimitMarginPercent`, rendered only when set |
| `PlayerLimitMarginMinimum`       | int    | `32`       | The backstop's smallest margin over `PlayerLimit`, in accounts; by default the admission lane's concurrency, the admissions that run at once without seeing each other. Admissions passed within one tick before the tick publishes them can add about a hundred more under a reconnect storm, which the percentage covers from a limit of about 640 ([the backstop](world-player-limit.md#the-backstop)). Range `0`–`100000`. Chart value `server.game.playerLimitMarginMinimum`, rendered only when set |
| `PartyInviteTimeoutSeconds`      | int    | `60`       | Seconds a party invite stays open before it expires. Range `1`–`3600` |
| `PartyInvitesPerMinute`          | int    | `30`       | How many party invites one character may send in any sliding 60 seconds (#944). The invite packet and `/invite` share the one budget; every invite that looks its target up counts, whatever it finds, and one past the budget is answered `TooFast` without looking anything up. It limits invite spam. `0` or below turns the limit off. The default is in `appsettings.json`, not in code |
| `PartyLeaveGraceSeconds`         | int    | `60`       | Seconds a character who stopped being a member may stay in the party's instance before it is moved to town. Range `1`–`3600` |
| `PartyReturnRetrySeconds`        | int    | `5`        | Seconds before that move to town, when it failed (a town lookup or build that faulted), is tried again, at most 5 times while the character is still in that instance and not back in the party (#700). Range `1`–`3600` |
| `PartyExperienceModeCooldownSeconds` | int | `60`      | Seconds after a switch of the party's experience mode before the leader may switch it again. Range `0`–`86400` (`0` turns the wait off) |
| `PartyHealthPerExtraPlayer`      | float  | `0.6`      | Creature health added per player present beyond the first in a party's instance, as a share of its base (`0.6` is +60 %). `0` or more; startup refuses anything else |
| `PartyEligibilityRange`          | float  | `60`       | Metres, on X/Z, from a corpse within which a party member not in the creature's encounter still shares the kill's loot and experience. At least `1`; its own setting, not tied to `InterestRadius` |
| `PartyExperienceBonusPerExtra`   | float  | `0.10`     | Experience added to a shared kill per counted member beyond the first (`0.1` is +10 %). `0` to `10`; startup refuses anything else |
| `PartyExperienceLevelGap`        | int    | `5`        | A character this many levels or more above a creature gets no experience from it, in a party or solo. Range `1`–`1000` |
| `TradeRequestTimeoutSeconds`     | int    | `30`       | Seconds a face-to-face trade request stays open before it expires (#1175, [trading](trading.md)). Range `1`–`3600` |
| `TradeRequestsPerMinute`         | int    | `30`       | How many trade requests one character may send in any sliding 60 seconds (#1175). Every request that looks its target up counts, whatever it finds, and one past the budget is answered `TooFast` without looking anything up. It limits request spam. `0` or below turns the limit off. The default is in `appsettings.json`, not in code |
| `Items:Rarity:{Normal,Elite,Rare,Boss}` | `MagicPct`, `RarePct` (double) | `22`/`3`, `32`/`8`, `40`/`15`, `50`/`50` | The odds, in percent, that an equipment drop rolls Magic or Rare, by the rarity of the creature that drops it; Common is the rest (#1179, [item modifiers](item-modifiers.md)). A chest or a barrel uses `Normal`. Each finite, `0`–`100`, the two adding up to at most `100`; read at startup, and anything else stops the start |
| `Items:SellFactor:{Magic,Rare,Unique}` | int | `2`, `4`, `6` | What a vendor sale pays for a copy of each rarity, as a multiple of the template's `SellPrice` (a Common copy pays it once); the buyback costs what the sale paid (#1179, [vendors](inventory-and-saves.md)). Each at least `1`; read at startup, and anything else stops the start. Sent to the client with the character select, one factor per rarity (`ItemPricesDto`, #1221) |
| `Items:UnidentifiedSellPercent`  | int    | `50`       | What a vendor sale of an unidentified item pays, in percent of what it would pay identified, rounded down; the buyback costs what the sale paid (#1179, [identification](inventory-and-saves.md#identification-at-the-resonance-workbench-1179)). Range `0`–`100`; read at startup, and anything else stops the start. Sent to the client with the character select (`ItemPricesDto`, #1221) |
| `Items:IdentifyCost`             | ulong  | `0`        | The gold identifying one item at the Resonance Workbench costs (#1179). `0` spends nothing and needs no gold; above it, the cost is paid through the wallet, which leaves out gold a trade holds. At most `MaxGold`; read at startup, and anything above it stops the start. Sent to the client with the character select (`ItemPricesDto`, #1221) |
| `Items:SealedRarePct`            | double | `5`        | The share, in percent, of rolled rares whose best prefix or suffix drops sealed, adding nothing until it wakes (#1180, [Awakening](item-modifiers.md#awakening)). `0` seals none and `100` every rare with an affix, neither with a draw; any share between draws once per rare, after its name. Finite, `0`–`100`; read at startup, and anything else stops the start |
| `Items:Awakening:Weights:{Normal,Elite,Rare,Boss}` | int | `1`, `3`, `6`, `20` | The points a kill of a creature of each rarity gives every worn sealed affix of each character that shares the kill; damage dealt to one gives the weight times the share of its maximum health removed (#1180). `0` gives nothing for that rarity. Each `0`–`10000`, which keeps a hit's points, worked out in 64 bits, from overflowing; read at startup, and anything else stops the start |
| `Items:Awakening:LevelGap`       | int    | `5`        | How many levels below the character a creature may be and still give Awakening points (#1180): one more levels below gives nothing, by kill or by damage. At least `0`; read at startup, and anything else stops the start |
| `Items:Awakening:TierUpChancePct` | double | `20`      | The chance, in percent, that a sealed affix wakes one tier better, or is polished when no better tier is within reach (#1180). `0` and `100` draw nothing. Finite, `0`–`100`; read at startup, and anything else stops the start |
| `Items:ImprintCost:{tier}`       | ulong, keyed by tier rank | `9`: `25`, `8`: `75`, `7`: `200` | The gold imprinting a glyph at the Resonance Workbench costs, by its modifier's tier rank (T9 the weakest; #1180 part C, [extraction](item-modifiers.md#extraction)); `0` spends nothing. Paid through the wallet, which leaves out gold a trade holds, and paid in full when the imprint bricks the item. Configured tiers are merged into the defaults, so configuration can change a tier's cost or add a tier but never remove one. Each key `1`–`9` and each cost at most `MaxGold`; read at startup, and anything else stops the start. A glyph whose tier has no cost (a later `/reload items` added a tier with no configuration) is answered `InternalError` before any gold, and logged at Error. Every priced tier, after the merge, is sent to the client with the character select (`ItemPricesDto`, #1221) |
| `Items:Imprint:InstabilityMinPct` | int   | `20`       | The least hidden instability one imprint adds to its item (#1180 part C): each imprint adds one whole-number draw, uniform between this and `InstabilityMaxPct`, both included, and the item bricks at a total of `100` ([extraction](item-modifiers.md#extraction)). The total is never sent, shown, logged or exported. `0 <= InstabilityMinPct <= InstabilityMaxPct <= 100`; read at startup, and anything else stops the start |
| `Items:Imprint:InstabilityMaxPct` | int   | `45`       | The most hidden instability one imprint adds (#1180 part C). With the defaults the first two imprints never brick an item and the third does about 44 % of the time; a maximum of `55` gives about 5 % on the second. `0 <= InstabilityMinPct <= InstabilityMaxPct <= 100`; read at startup, and anything else stops the start |
| `Talents:FreeRefundMaxLevel`     | ushort | `10`       | The highest level at which refunding talent nodes at the Lectern of Paths is free (#1181 part C, [talents](talents.md#refunding-at-the-lectern)); from the next level each node costs `RefundBasePrice` plus `RefundPricePerLevel` for each level after that one, the total the per-node price times the nodes refunded, paid through the wallet, which leaves out gold a trade holds. Read at startup. The per-node price at the character's level is sent on every `SMSG_TALENT_STATE` (`RefundPricePerNode`) |
| `Talents:RefundBasePrice`        | ulong  | `100`      | The gold one talent node costs to refund at the first level past `FreeRefundMaxLevel` (#1181 part C). At most `MaxGold`; read at startup, and anything above it stops the start (`TalentConfigurationValidation`) |
| `Talents:RefundPricePerLevel`    | ulong  | `25`       | The gold one talent node costs more for each level after the first paying one (#1181 part C): with the defaults 100 at level 11, 200 at 15, 575 at 30 and 2,325 at 100. 25 doubles the price over the forest's remaining levels, so a full reset of a level-15 character (18 nodes, 3,600 gold) costs about what the forest's one-time quests pay in all, while one misplaced node costs 100-200 gold. At most `MaxGold`; read at startup, and anything above it stops the start (`TalentConfigurationValidation`) |
| `Movement:InputCatchUp`         | TimeSpan | `00:00:00.250` | The server time of movement a character may bank (#1267, [packet handlers](packet-handlers.md)): each `CMSG_PLAYER_INPUT` that may move spends one 1/60 s step of the character's movement budget, which server time refills (at 60 steps a second plus `Movement:ClockDriftAllowancePercent`) and which holds at most this much (250 ms is 15 steps), so inputs that queued behind a late tick or a network stall still move it while a client sending faster than time passes is held to it. An input over the budget is answered standing (its sequence advances, its ack carries the unchanged position and zero velocity), counted in `world.movement.inputs_over_budget`, and the first per character logged as one Warning; the connection is not closed. From `00:00:00.017` (one step) to `00:00:02`; read at startup, and anything else stops the start (`MovementConfigurationValidation`) |
| `Movement:ClockDriftAllowancePercent` | double | `0.5` | How much faster than server time the movement budget refills, in percent (#1267): 60 steps a second times `1 + this / 100`. A client sends one input per 1/60 s of its own clock, which commonly runs 10 to 100 parts per million off the server's; with no allowance a client 50 ppm fast drains the 15-step catch-up in about 83 minutes of play and is answered standing (and warned) from then on. With the default it never is, however long it plays. It is also the most a modified client gains: at `0.5`, 0.5 % above its speed. From `0` to `5`; read at startup, and anything else, NaN included, stops the start (`MovementConfigurationValidation`) |
| `MaxActiveQuests`                | int    | `20`       | How many quests a character may hold at once; an accept past it is answered `LogFull` (#433). Range `1`–`100` |
| `QuestResets:DailyResetTime`     | TimeSpan | `04:00:00` | The time of day at which daily, weekly and monthly quests come back (#710). UTC, the same moment for every character. At least `00:00:00` and below `1.00:00:00`. Read at startup; an invalid value stops the start |
| `QuestResets:WeeklyResetDay`     | DayOfWeek | `Monday` | The day on which weekly quests come back, at `DailyResetTime` (#710). UTC, the same moment for every character. Must be a day of the week. Read at startup; an invalid value stops the start |
| `QuestResets:MonthlyResetDay`    | int    | `1`        | The day of the month on which monthly quests come back, at `DailyResetTime` (#710). UTC, the same moment for every character. Range `1`–`28`, so every month has the day. Read at startup; an invalid value stops the start |
| `MaxIgnoredCharacters`           | int    | `50`       | How many characters one character may ignore (#723); `/ignore` past it is refused with a system line. Range `1`–`500` |
| `MaxAurasPerUnit`                | int    | `32`       | How many auras one unit may hold at once; a new aura past it is refused and logged (auras). Range `1`–`256` |
| `CrowdControlDiminishWindow`     | TimeSpan | `00:00:06` | The PvP diminishing window (#770): a stun, root or silence one character puts on another lands at full, half, then a quarter of its duration, and the next is refused ("Immune"), counted per type on the target whoever cast it, until none of that type has landed on it for this long. A refused one does not restart the window. Creatures never diminish, and slows never do. Above `0` and at most `00:00:07`; startup refuses anything else |
| `ChatMessagesPerMinute`          | int    | `10`       | How many player chat messages one character may send in any sliding 60 seconds (#722). Plain chat, `/p`, `/w` and `/ignore` (#723) share the one budget; other commands (`/invite`, `/pvp`, ...) are not counted (invites have their own budget, `PartyInvitesPerMinute`), and a message that is refused (unknown whisper target, not in a party, usage error) does not use any of it. A message over the limit is not delivered and the sender is told how many seconds to wait. `0` or below turns the limit off. The default is in `appsettings.json`, not in code |
| `TickThreadGuard`                | bool   | `false`    | Turns on the tick-thread assertion (#639): instance membership, the instance registry's indexes, parties, trades, who is online and ignore lists throw `InvalidOperationException` when changed from any thread but the world tick. For development and tests (set `Game__TickThreadGuard=true` in the environment of a local World server); off, each check costs one read of a flag. Read once, when the world server starts |
| `TickThreadCpu`                  | int?   | unset      | Linux only (#1002): the CPU the tick thread runs on alone; every other thread of the world is kept off it and off its hyperthread siblings. Unset, nothing is pinned. Startup refuses a negative value, one above `1023`, a CPU the process may not run on, and one whose core is every CPU the process has; on another system, or when a call fails, one warning is logged and the tick runs unpinned. Server GC binds a heap thread to every CPU unless `DOTNET_GCHeapAffinitizeRanges` lists every CPU but that core. Chart values `server.tickThread.cpu` and `server.tickThread.gcHeapAffinitizeRanges`, each rendered only when set ([world simulation](world-simulation.md), "Tick thread placement"). Read once, when the tick thread starts |

```json
"Game": {
  "WorldId": 1,
  "PlayerRadius": 2000,
  "MaxCharactersPerAccount": 5,
  "CharacterLoadTimeoutSeconds": 15,
  "ScriptHotReloadIntervalSeconds": 5,
  "ExperienceBandDecay": 0.75,
  "CreatureLocomotion": "Waypoint",
  "CrowdIncludesPlayers": false,
  "CreatureAgentRadius": 0.6,
  "MeleeSlotCount": 6,
  "MeleeSlotRadius": 1.5,
  "MaxGold": 9999999999,
  "CharacterSaveInterval": "00:05:00",
  "PvpOffDelay": "00:05:00",
  "InterestRadius": 50,
  "InterestRemoveMargin": 10,
  "MaxPartySize": 6,
  "AbandonedInstanceLifetimeMinutes": 15,
  "InstanceCreateCooldownSeconds": 10,
  "PartyInviteTimeoutSeconds": 60,
  "PartyInvitesPerMinute": 30,
  "PartyLeaveGraceSeconds": 60,
  "PartyReturnRetrySeconds": 5,
  "PartyExperienceModeCooldownSeconds": 60,
  "PartyHealthPerExtraPlayer": 0.6,
  "PartyEligibilityRange": 60,
  "PartyExperienceBonusPerExtra": 0.10,
  "PartyExperienceLevelGap": 5,
  "TradeRequestTimeoutSeconds": 30,
  "TradeRequestsPerMinute": 30,
  "MaxActiveQuests": 20,
  "QuestResets": {
    "DailyResetTime": "04:00:00",
    "WeeklyResetDay": "Monday",
    "MonthlyResetDay": 1
  },
  "MaxIgnoredCharacters": 50,
  "MaxAurasPerUnit": 32,
  "CrowdControlDiminishWindow": "00:00:06",
  "ChatMessagesPerMinute": 10
}
```

### Creature locomotion

`CreatureLocomotion` selects which `ICreatureLocomotion` each `MapInstance` builds:

- **`Waypoint`** (default) — walks a navmesh path with no awareness of other agents. Two creatures sent to the same point occupy it.
- **`Crowd`** — DotRecast `DtCrowd`. Agents actively steer around one another, and around players when `CrowdIncludesPlayers` is set. A map with no baked navmesh falls back to `Waypoint` and logs a warning naming the map.

Under `Crowd`, player agents exist only as obstacles: `PlayerInputHandler` remains the sole authority on where a character is, and the crowd never writes a character's position.

Before enabling `Crowd` on a busy map, note that DotRecast budgets roughly 25 agents per crowd at about 0.5 ms per frame, there is one crowd per `MapInstance`, and there is no agent cap.

### Creature levels, stats and the experience band

A creature's level is rolled from its template's `MinLevel`–`MaxLevel` at spawn, except on a procedural map with
depth bands (`ProceduralDepthBands`), where it is rolled from the band of the piece it spawns in (set pieces from the
highest band, the boss at its top); see docs/map-generation.md. Health, damage and
experience then come from the `CreatureBaseStats` row for that level, scaled by the template's own
modifiers and by its `CreatureRarity` (`Normal`, `Elite`, `Rare`, `Boss`) through
`CreatureRarityModifiers`. Both tables are seeded and tuned as data, so rebalancing is a migration
rather than a code change.

A template may set `Exp` to override the derived experience outright — `null` means derive, and any
value including `0` is used verbatim, which is why the column is nullable.

`MapTemplate.MinLevel`/`MaxLevel` **do not constrain spawning.** A level 6 creature in a 1–5 map is
legal. The band's only job is scaling rewards: a player outside it earns
`ExperienceBandDecay ^ levelsOut` of the experience, symmetrically and with no grace, so one level out
pays 75% and nine levels out pays 7.5%. A map with either bound unset is unbanded and scales nothing.

These numbers are provisional. They are calibrated against a player whose health does not change with
level, which is a known gap — creature and character numbers are to be revisited together once gear and
character stat scaling exist to compensate.

### Melee slots and attack range

`MeleeSlotRadius` **must not exceed the creature attack range** (`CreatureCombatScript.AttackRange`, currently `1.5`). Set it higher and creatures walk to their slot, arrive, and stand outside attack range dealing no damage. The range attribute permits it, so the World server logs a warning at instance construction naming both values.

The slot count is bounded by the ring's circumference. At radius `1.5` there are about `9.42` units of ring; with a `1.2` agent diameter (twice the default `CreatureAgentRadius`), six slots leave `1.57` between adjacent centres, while eight leave `1.18` — narrower than one creature.

---

## Script Hot Reload (`ScriptHotReloadOptions`)

Section in `appsettings.json`: `"Scripts:HotReload"` (World server only). Hot reload compiles every C# file in its
directory and loads the `AiScript` types into the running world ([world simulation](world-simulation.md)), so it is a
**development feature: on in Development, off in every other environment**, production included. Off, the world server
creates and watches nothing on disk and compiles or loads no script at runtime, so it runs on a read-only root
filesystem; the reloader the world starts still starts, and every poll finds nothing. The world server logs once at
startup whether it is on, and the directory it watches when it is. Read once, when the world server starts.

| Key         | Type   | Default            | Description |
|-------------|--------|--------------------|-------------|
| `Enabled`   | bool?  | unset              | `true` or `false` turns hot reload on or off in any environment; unset, it is on only when the host environment is `Development` |
| `Directory` | string | `Scripts/HotReload` | The directory watched (and created when hot reload is on), relative to the working directory unless absolute; built with the platform's separator |

To turn it on outside Development, for example on a test world: `Scripts__HotReload__Enabled=true` in the
environment, with `Scripts__HotReload__Directory` pointing at a writable directory when the root filesystem is
read-only.

---

## Regeneration and Ward (`RegenConfiguration`)

Section in `appsettings.json`: `"Regen"` (World server only). Times are seconds; the rules are in
[World simulation](world-simulation.md) ("Regeneration carries the fraction of a point" and, for the ward, "Combat
reads the derived stats").

| Key                                 | Type  | Default | Description |
|-------------------------------------|-------|---------|-------------|
| `CombatLeaveDelaySeconds`           | float | `5`     | Seconds after the last hit received before a character counts as out of combat. Range `0.1`–`300` |
| `HealthRegenOutOfCombatPerStamina`  | float | `0.5`   | Health a second per point of Stamina, out of combat only. Range `0`–`1000` |
| `ManaRegenPctInCombat`              | float | `1`     | Percent of maximum mana regenerated a second in combat (#1181), scaled by the gear's increased mana regeneration; a cast does not pause it. `0` turns it off. Range `0`–`100` |
| `ManaRegenPctOutOfCombat`           | float | `4`     | The same, out of combat. Range `0`–`100` |
| `WardRechargeDelaySeconds`          | float | `4`     | Seconds without any damage taken before a ward starts to recharge (#1178), for characters and creatures. Any damage restarts it, damage the ward did not take included. Doubled for a character holding the Unbroken keystone (#1181 part D). Range `0`–`60` |
| `WardRechargeSeconds`               | float | `2`     | Seconds a recharging ward takes from empty to full (#1178); it refills linearly from where it stood. `0` fills it at once when the delay ends. Range `0`–`60` |

```json
"Regen": {
  "CombatLeaveDelaySeconds": 5.0,
  "HealthRegenOutOfCombatPerStamina": 0.5,
  "ManaRegenPctInCombat": 1.0,
  "ManaRegenPctOutOfCombat": 4.0,
  "WardRechargeDelaySeconds": 4.0,
  "WardRechargeSeconds": 2.0
}
```

The section is read once at startup (`IOptions<RegenConfiguration>`), so a change needs a restart; a character takes
the values at select and a creature at its spawn.

---

## REST API Services

The REST API is one binary that runs the API services `Application:Services` names (#794,
[API services](api-services.md)). Production runs each service in its own release (#802).

| Key | Type | Default | Description |
|-----|------|---------|-------------|
| `Application:Services` | string[], or one string | unset: all four | The services this process runs, any of `identity`, `worlds`, `commerce` and `distribution`, without regard to case; they run in that order whatever the order given. Unset, the process runs all four. An empty list or an unknown name stops startup, naming the setting. Helm `services`, rendered as `Application__Services__<n>` only when given |
| `Application:Startup:AuthSchemaWaitSeconds` | int | `300` | How long a process without identity waits at startup until the auth database has no migration its build knows of pending (identity migrates it), checking every 5 s, before it fails, naming the setting. Whole seconds, at least 1. Helm `startup.authSchemaWaitSeconds`, rendered only for a release without identity, together with a `startupProbe` that allows the wait and a minute more |

```bash
Application__Services__0=worlds
Application__Startup__AuthSchemaWaitSeconds=300
```

What each service reads. A process reads the union for the services it runs, and nothing it does not read is required
of it; `appsettings.json` keeps every service's non-secret defaults.

| Setting | identity | worlds | commerce | distribution |
|---|:-:|:-:|:-:|:-:|
| `Application:Services` | yes | yes | yes | yes |
| `Database:Auth:ConnectionString` | yes | yes | yes | yes |
| `Database:Worlds:<id>:Characters:ConnectionString` | yes | yes | | |
| `Database:Worlds:<id>:World:ConnectionString` | | yes | | |
| `Application:Cache:{Host,Username,Password}` | yes | yes | yes | |
| `Application:Authentication:{ValidationKeys,Issuer,Audience,ValidateIssuer,ValidateAudience,ClockSkewInMinutes}` (token validation) | yes | yes | yes | yes |
| `Application:Authentication:{SigningKey,SigningKeyId}` and `Application:GameAuth:HostKey` (any other process refuses to start with `SigningKey` set) | yes | | | |
| The rest of `Application:Authentication` (token lifetimes, the refresh cookie, the login, registration and email-change limits) | yes | | | |
| `Application:StoreAuthentication:*`, `Application:SteamWebLink:*`, `Application:GameWorkloads:*`, `Kestrel:Endpoints:GameInternal:*`, `Application:Email:*`, `Application:Notification:*` | yes | | | |
| `Application:StoreAuthentication:{Environment,SteamIdentityPrefix}` | yes | | yes | |
| `Application:Templates:*`, `Application:MapAssets:*`, `Application:PublicWorldId`, `Application:PublicPopulationReference`, `Application:PublicSiteUrl`, `Application:Previews:*`, `Application:Balance:*` | | yes | | |
| `Application:Commerce:*` | | | yes | |
| `Application:Distribution:*` | | | | yes |
| `Application:ForwardedHeaders:*`, `Application:RateLimiting:{Enabled,AnonymousPermitsPerMinute,AuthenticatedPermitsPerMinute,ExemptSources}`, `Application:ApiDocs:Enabled` | yes | yes | yes | yes |
| `Application:RateLimiting:{ClientAuthPermitsPerMinute,WorkloadPermitsPerMinute}`, `Application:LoadTest:*`, `Application:WorldPlaces:*` | yes | | | |
| `Application:Startup:AuthSchemaWaitSeconds` | | yes | yes | yes |

Commerce binds `Application:StoreAuthentication` without identity's validator, since it reads only those two keys
(purchases and licences are scoped by them); a process running both binds the section once. The Helm chart renders a
service's values only into a release that runs it, and a chart-managed Secret holds only that release's keys
([API services](api-services.md#deploying-with-the-chart)); its `ci/test.sh` checks that a release of each service
alone renders exactly the settings of that service's column the chart sets.

**Local runs.** Identity refuses to start without `Application:StoreAuthentication:SteamAppId` and
`SteamPublisherKey`, in every environment; the API's `appsettings.Development.json` holds placeholders (Steam's test
app id 480 and a dummy publisher key), which only a Steam sign-in would use. A local world also needs
`Application:GameWorkloads:Servers`, the named Kestrel endpoints (`Public`, `PublicHttp` and `GameInternal` with its
certificate) and, on the world server, `Hosting:Security` and `World:Admission`: the Aspire AppHost passes them as
environment variables, and `tools/Avalon.LocalDev setup` writes them to the user-secrets of the API and of the world
server ([Development setup](development-setup.md#from-clone-to-client-in-world)).

---

## REST API Worlds

The API serves any number of worlds, one per `Worlds` row in the auth database (#523). Each world has its own world database (content) and characters database; only the auth database and Redis are shared. Adding a world is a configuration change only. The world servers are unchanged: each serves one world, from its own `Database:World` and `Database:Characters`.

| Key | Description |
|-----|-------------|
| `Database:Auth:ConnectionString` | The shared auth database |
| `Database:Worlds:<id>:World:ConnectionString` | World `<id>`'s content database |
| `Database:Worlds:<id>:Characters:ConnectionString` | World `<id>`'s characters database |

`<id>` is the world's id in the auth `Worlds` table. The environment form is `Database__Worlds__2__World__ConnectionString`. A process reads only the strings of the databases its services read: both for worlds, the Characters string for identity, none for commerce or distribution.

```json
"Database": {
  "Auth": { "ConnectionString": "…" },
  "Worlds": {
    "1": { "World": { "ConnectionString": "…" }, "Characters": { "ConnectionString": "…" } },
    "2": { "World": { "ConnectionString": "…" }, "Characters": { "ConnectionString": "…" } }
  }
}
```

**Startup refuses to run**, in a process that reads a world database, naming the setting (never its value), when there is no world, a world id is not a positive integer up to 65535 written without leading zeros or sign, a world lacks a string the process reads, or a string is blank. The check runs right after the other startup validations (see [Startup Validation](#startup-validation)), before any database call. It is not an options validation, so OpenAPI generation, which skips that startup work, needs no world configured.

**At startup** a process running identity migrates the auth database (a failure stops it), and any other waits for it ([REST API Services](#rest-api-services)). Then each process checks the world databases it reads, without migrating them: each world server migrates its own. A world that cannot be reached is logged with its id and the exception type and answers 503, while the other worlds serve, until a recheck in the background reaches its databases (after 5 seconds, then at doubling intervals of at most a minute; [Multi-world API](api-worlds.md#startup-and-availability)). Every unreachable world adds the driver's connect timeout to startup.

**Routes:** world content and characters are under `/world/{worldId}/...`. A world this API is not configured for, or that the caller may not enter, answers 404 (the same 404 either way); an unavailable world answers 503. `GET /character` lists the caller's characters on every world, with `unavailableWorlds`; `GET /world` says for each world whether it is `configured` and `available`. The anonymous `/public/...` routes are `GET /public/world`, `GET /public/world/{worldId}/item/{id}`, `GET /public/world/{worldId}/ability/{id}` and `GET /public/world/{worldId}/talents` (#1181): they serve only worlds every player may enter unless the caller is signed in and may enter more, the list omits unavailable worlds, and any other world answers the same 404 (503 when its databases failed). Character ids are unique only within one world, so a consumer keys a character by `(worldId, id)`. The Redis presence keys name the world too (`presence:world:{worldId}:character:{id}`, #556), and one character's presence is `GET /world/{worldId}/observability/character/{id}`, under the same 404/503 world check; `GET /observability/online` and `GET /observability/instance/{instanceId}` stay cross-world.

**Helm:** a `worlds` map, keyed by world id. A release renders the strings of the parts its services read; one that runs only commerce or distribution ignores it.

- Chart-managed Secret (no `existingSecret`): give `worlds.<id>.world.connectionString` and `worlds.<id>.characters.connectionString`, from files (`--set-file`). The chart's Secret holds them under `database-world-<id>-connection-string` and `database-characters-<id>-connection-string`.
- `existingSecret`: give no strings. Your Secret holds each world's two keys, under those default names or the names you set in `worlds.<id>.worldKey` / `worlds.<id>.charactersKey` (custom names are accepted only with `existingSecret`). A world with no custom names is still listed, for example `--set worlds.2.worldKey=`. Add the keys to the Secret before upgrading.
- The auth string, `database.auth.connectionString`, is required with a chart-managed Secret (from a file, `--set-file`; trimmed, so a blank one is refused too) and must be left empty with `existingSecret`, whose Secret holds it under `database-auth-connection-string` (#564).
- The chart refuses to render with no world, a world id the API would refuse, a world missing one of its strings (chart-managed), a string given inline with `existingSecret`, a key that is not a valid Secret key name, a key two settings would read (the chart's own keys included), and the removed `database.world` / `database.characters` values.

The API's `appsettings.json` lists no world, so the published image ships none. Local development gets world 1 (the docker compose databases) from `appsettings.Development.json`, which only the Development environment loads, and the Aspire AppHost sets the same pair. Every other environment has exactly the worlds its environment variables or Helm values give it, and a process that reads a world database refuses to start with none.

The settings below are the worlds service's.

**`Application:PublicWorldId`** (optional `ushort`): the world `GET /public/world` names as `defaultWorldId`. It falls back to the first world the caller may read when unset, or when that world is unavailable or not readable by the caller, so set it to the live world in a deployment.

**`Application:PublicPopulationReference`** (optional `int`, no default; Helm `publicPopulationReference`, rendered only when set): the head count that reads as busy for a world with no player limit, so the public realm list can band its population (Low below a third of it, Medium below two thirds, High from there; such a world never reads Full). A world with a player limit bands against that limit instead. Unset, a world with no limit shows no population. It must be positive; zero or less stops the API at startup, naming the setting.

**`Application:PublicSiteUrl`** (optional string, no default; Helm `publicSiteUrl`): the public website's base URL, e.g. `https://avalon.example`. It must be an absolute http or https URL with no query or fragment (a trailing slash is dropped); anything else stops the API at startup, naming the setting. `GET /public/preview/item/{id}` and `/ability/{id}` (link previews for bots that run no JavaScript; `?world=N`, else the default world) name `<PublicSiteUrl>/item/{id}` as the page's `og:url`, adding `?world=N` only when `world` was given. Unset, a preview leaves `og:url` out and its link is relative (`/item/{id}`).

**`Application:Templates`** (live template editing; defaults in the API's `appsettings.json`):
- `EditableWorlds` (list of world ids, default empty; Helm `templates.editableWorlds`, rendered as indexed env `Application__Templates__EditableWorlds__0`, `__1`, ...): the worlds on which an admin may `PUT` item, ability and creature templates. A `PUT` for any other world answers 403 `This world is not editable`, so with the default no world is editable. An edit reaches the running world on save, so keep production worlds out. The Aspire AppHost lists the local Development world (the id it keys the world databases by).
- `ReloadTimeout` (TimeSpan, default `00:00:10`; Helm `templates.reloadTimeout`): how long a save waits for the world server to answer its reload request over Redis before the response reports the reload `pending`. The save is already committed either way. It must be greater than zero, else the API refuses to start, naming `Application:Templates:ReloadTimeout`.

Both Helm values render only when set.

**`Application:Previews`** (defaults in the API's `appsettings.json`): `SiteName` (`og:site_name` and the not-found title; left out when empty), `AbilityColour` and `RarityColours` (an `ItemRarity` name to a `#RRGGBB` colour; the `theme-color` of an ability and of an item of that rarity). They mirror the Dashboard's `rarity.ts`. A missing or malformed colour leaves `theme-color` out; it never fails the request. Override one with e.g. `Application__Previews__RarityColours__Unique`.

---

## World Maintenance and Readiness

Maintenance is stored per world in the shared auth database (`MaintenanceEnabled`, revision, and a UTC deadline). It survives a world server restart. The world process loads it after the world and before opening the listener, subscribes to revision notifications, and rereads the database every five seconds if a notification is missed. Both reads run off the simulation tick; the next tick applies the newest revision read, then sends the warning due and, at the deadline, closes the sessions. Players may enter throughout the scheduled countdown. At the deadline only Admin accounts may enter; the listener stays open so they can verify access.

Admin operators can use `POST /world/{id}/maintenance` with optional JSON `{"graceMinutes": 5}`, `DELETE /world/{id}/maintenance`, and `GET /world/{id}/maintenance`. The grace defaults to five minutes and accepts whole minutes from 1 to 60. An Admin already in that world can also use `/maintenance on [minutes]`, `/maintenance off`, and `/maintenance status`. Repeating `on` preserves the first deadline; `off` cancels the remaining warnings and advances the revision.

The public `WorldStatus` is derived: an active cutoff gives `Maintenance`; before the deadline a fresh ready heartbeat gives `Online`, and no heartbeat gives `Offline`. The world refreshes a five-second Redis heartbeat each second only while its listener is open and simulation ticks complete. The API's `WorldDto.Ready` reports that heartbeat separately from `Available`, which means the API process serving the request has that world configured and reached its databases at startup. World create and general update requests cannot set status.

At enable, the world broadcasts a System chat warning. It warns again at three minutes, one minute, thirty seconds, and every second from ten through zero that falls within the grace. At zero it sends the warning before a maintenance disconnect, stops processing authenticated non-Admin packets, then runs the normal despawn and save path. Admin sessions remain connected. The REST game admission (the world list it offers, a join ticket's issue and its redemption), character select, and final spawn enforce the deadline; if the authoritative maintenance row cannot be read, a new entry is refused.

A non-Admin gets no join ticket for a world past its deadline (`WorldUnavailable`), so the client should show a maintenance message for such a world. It must also understand `DisconnectReason.Maintenance` from the shared wire schema and show a maintenance message for it.

## World Shutdown Drain

Section in `appsettings.json`: `"World:Shutdown"` (World server only, #768).

| Key          | Type     | Shipped    | Purpose |
|--------------|----------|------------|---------|
| `DrainTime`  | TimeSpan | `00:00:00` | How long a stopping world warns its players and waits for them to leave. `0` closes everyone at once, as before |
| `SaveMargin` | TimeSpan | `00:00:30` | What the close and the character saves get after the drain. At least 21 s: the shutdown's 20 s wait for saves (`WorldServer.DefaultSaveDrainLimit`) plus the drain's 1 s backstop |

On a stop (SIGTERM: a rollout, a node drain, an eviction) the world stops its listener, then warns players on the maintenance schedule ("The world restarts for an update in 5 minutes.", then 3 min, 1 min, 30 s and each second from 10, then "Restarting now."). The drain ends at its deadline, or as soon as no non-Admin player is connected; the world then closes every session, Admins included, and saves. The drain is held in memory only: it never touches the persisted maintenance row, so the next start is not in maintenance, and persisted maintenance runs on beside it. During the drain the realm list shows the world `Offline`, since its ready heartbeat has stopped.

The host's stop timeout is `DrainTime + SaveMargin` (30 s with the shipped values, the .NET default). The Helm chart takes `shutdown.drainSeconds` (default 0) and `shutdown.saveMarginSeconds` (default 60, at least 21), renders them into `World__Shutdown__DrainTime` and `World__Shutdown__SaveMargin`, and sets `terminationGracePeriodSeconds` to drain + margin + 15, so Kubernetes never kills the pod mid-countdown.

---

## World Metrics Export

The world server exports traces, metrics and logs over OTLP (`UseOtlpExporter` in `Avalon.ServiceDefaults`) when
`OTEL_EXPORTER_OTLP_ENDPOINT` is set. The OpenTelemetry SDK reads its `OTEL_*` settings through `IConfiguration`. The
world chart renders them from `otel` values, and only when `otel.endpoint` is set:

| Value | Renders | Default | Purpose |
|---|---|---|---|
| `otel.endpoint` | `OTEL_EXPORTER_OTLP_ENDPOINT` | empty: nothing is exported | The collector, e.g. `http://otel-collector:4317` (OTLP gRPC) |
| `otel.serviceName` | `OTEL_SERVICE_NAME` | the release's full name | The `service.name` resource attribute |
| `otel.resourceAttributes` | `OTEL_RESOURCE_ATTRIBUTES` | `{}` | Extra resource attributes, e.g. `{deployment.environment: production}`. `avalon.world.id` always comes first, from `server.game.worldId`, and a value for it here is ignored |
| `otel.metricExportIntervalMs` | `OTEL_METRIC_EXPORT_INTERVAL` | empty: the SDK's 60000 | How often metrics are exported, in milliseconds. A positive integer; with `otel.endpoint` set, anything else refuses to render (with no endpoint the value is not read) |

The load-test world sets `otel.metricExportIntervalMs: 10000`, so each 60-second window of a
[load-test ramp](load-testing.md) holds six samples of every series. A rate needs two samples in its window, and with
the default 60 seconds a 60-second window has one. Leave it unset elsewhere: a shorter interval multiplies what every
world pushes to the collector and stores in Prometheus.

---

## REST API JWT Signing Key

Sections: `Application:Authentication` and `Application:GameAuth` (**the private keys are never committed to source
control**, #482). Access tokens are ES256 only since #801: identity signs them with its private key under a key id,
and every API service checks them with the public key that key id names, so no other service can mint one.

| Key | Type | Default | Description |
|-----|------|---------|-------------|
| `Application:Authentication:SigningKey` | string | _(required by identity)_ | The EC P-256 private key identity signs with, PKCS#8, as PEM or as the base64 of its DER. A process that does not run identity refuses to start while it is set (an empty value counts as unset) |
| `Application:Authentication:SigningKeyId` | string | _(required by identity)_ | The key id (`kid`) written into each token's header, e.g. `2026-10`: at most 64 letters, digits, `.`, `_` and `-` |
| `Application:Authentication:ValidationKeys:<key id>` | string | _(none)_ | A public key, the base64 of its DER SubjectPublicKeyInfo (or PEM); not secret. Every service checks a token against the key its key id names. A process that signs accepts its own key without it listed (a listed key under its key id must be its own); any other refuses to start with none |
| `Application:GameAuth:HostKey` | string | _(required by identity)_ | The key identity's game-auth cryptography (proofs, replay receipts, the Steam OpenID state) derives its keys from, at least 32 bytes. Identity refuses to start without it. A deployment from before #801 gives it the value of its old HS256 key (`Application:Authentication:IssuerSigningKey`), from which they were derived then, so what was protected with them stays readable |

`JwtKeys.Create` runs while the host is built (`AvalonApiHost.CreateBuilder`), in every API process whatever its
services, and stops startup, naming the setting, for a missing or unparsable private key, a key on another curve than
P-256, a missing or malformed key id, a public key that does not parse or holds a private key, a public key listed
under identity's key id that is not its own, a private key in a process that does not sign, and a process with no key
to validate with. The game-auth host key is refused (`GameAuthHostKey.From`) when it is missing, has leading or
trailing whitespace, is shorter than 32 bytes in UTF-8, or is the HS256 key once committed to `appsettings.json`
(public now); it is checked before identity serves (`IdentityStartupCheck`), so the docs build needs none. A token is
checked only against the public key its key id names, and only when it is ES256 (`JwtKeys.Resolve`): `ValidAlgorithms`
is ES256 alone, so an HS256 token, an HMAC keyed with a public key, or a token naming an unknown key id finds no key.
HS256 is refused whatever is configured: `Application:Authentication:IssuerSigningKey`, the HS256 key of before #801,
is ignored, and a process that still has it logs one warning at startup naming it. The process logs at startup the key
ids it accepts. A process with `AVALON_OPENAPI_GENERATION_ONLY=true` makes a throwaway key in memory. The keys are
deliberately absent from `appsettings.json`.

```bash
# Development: user-secrets (the Avalon.Api project has a UserSecretsId); see docs/development-setup.md
dotnet user-secrets set "Application:Authentication:SigningKey" "$(cat jwt-es256.pem)" --project src/Server/Avalon.Api

# Everywhere else: environment variables
Application__Authentication__SigningKey=<the private key, PEM or the base64 of its DER>
Application__Authentication__SigningKeyId=2026-10
Application__Authentication__ValidationKeys__2026-10=<the base64 of the public key>
Application__GameAuth__HostKey=<random value, at least 32 bytes>
```

The Helm chart passes the private key and the host key, with the other secrets, through a Kubernetes Secret
(`secretKeyRef`), and only where identity runs: either one you manage, named by `existingSecret`, with the keys
`jwt-signing-private-key` and `game-auth-host-key`, both required, or one the chart creates from
`--set-file authentication.signingKey=<file>` and `--set-file gameAuth.hostKey=<file>`. The key id and the public keys
are plain values (`authentication.signingKeyId`, required where identity runs, and
`authentication.validationKeys.<key id>`, required where it does not). The chart renders no HS256 key. It refuses the
removed `authentication.legacyIssuerSigningKey`, whatever its value, saying to remove it and the Secret's old key
`jwt-signing-key`, and the removed `authentication.issuerSigningKey`, whose value belongs in `gameAuth.hostKey`. Key
generation and rotation: [Development setup](development-setup.md#rest-api-signing-key).

---

## REST API Docs

| Key | Type | Default | Description |
|-----|------|---------|-------------|
| `Application:ApiDocs:Enabled` | bool | `false` | Serves the OpenAPI document (`/openapi/v1.json`) and Scalar (`/scalar`) outside Development (#803). In Development they are always served; elsewhere only with this on. The Helm chart never sets it. The published document comes from the docs build (`AVALON_OPENAPI_GENERATION_ONLY`), which does not depend on it |

---

## REST API Login Limits

Section: `Application:Authentication`, read by identity (#478)

| Key                              | Type | Default | Description |
|----------------------------------|------|---------|-------------|
| `MaxFailedLoginAttempts`         | int  | `5`     | Password and MFA-code attempts at one username, from every source, before it is locked |
| `LockoutDurationMinutes`         | int  | `15`    | That budget's window, and how long the lock lasts |
| `MaxFailedLoginsPerSource`       | int  | `10`    | Attempts one source address may make, across every account, per window |
| `FailedLoginSourceWindowMinutes` | int  | `15`    | The source budget's window |
| `MaxFailedMfaAttempts`           | int  | `5`     | Codes one MFA hash allows |

The REST login, MFA verify and the current-password checks (password change, `POST /mfa/setup`,
`POST /pat`, `POST /pat/admin`) use the login policy in `Avalon.Infrastructure/Login` over the same Redis
budgets. Keep these limits consistent across identity replicas. The section is bound without validated
options, so identity's registration (`AddIdentity`) refuses a value below `1` at startup, naming the setting.

```bash
Application__Authentication__MaxFailedLoginAttempts=5
```

Each API process running identity logs its five limits as `Application:Authentication` at Information when it starts.

The per-source budget keys on the caller's address after the forwarded headers are applied, so behind a
proxy it needs [REST API Forwarded Headers](#rest-api-forwarded-headers) set up.

---

## REST API Forwarded Headers

Section: `Application:ForwardedHeaders`, read by every API service (#478 review)

| Key             | Type     | Default | Description |
|-----------------|----------|---------|-------------|
| `KnownProxies`  | string[] | `[]`    | Addresses of proxies whose `X-Forwarded-For` is believed, such as `10.0.0.2` |
| `KnownNetworks` | string[] | `[]`    | Networks of such proxies in CIDR form, such as a cluster's pod network `10.0.0.0/8` |
| `ForwardLimit`  | int      | `1`     | Proxy hops read from `X-Forwarded-For`, from the right |
| `RefusePlaintext` | bool   | unset: on everywhere but Development | Refuse, before any endpoint runs, a request a trusted proxy forwarded over plaintext (below) |

Loopback is always trusted, and nothing else is by default, which fails safe: a caller cannot choose its own
address. The address decides the caller's login source budget, so an ingress left out of these makes every
REST caller one source, and ten failures by anyone refuse REST logins for everyone for the window. Set them
wherever the API runs behind a proxy (docker, Kubernetes ingress, CDN), as narrowly as the deployment
allows.

- Startup refuses, naming the setting:
  - an entry that does not parse, or a network without a prefix;
  - a network wider than **/8 for IPv4** or **/32 for IPv6** (`0.0.0.0/0` and `::/0` included). A network
    that broad is not a proxy network, and every caller on it could choose its own source;
  - a `ForwardLimit` below 1.
- Outside Development the API logs a warning at startup when `KnownProxies` and `KnownNetworks` are both
  empty.
- A request that carries `X-Forwarded-For` from a peer that is not trusted is served with the peer's own
  address, and logged as a warning at most once a minute, with the number not logged since.
- A request with no peer address has its `X-Forwarded-*` headers removed before they are read (and is
  logged the same way), so it keeps no address and still gets the 400 below.

- **A request forwarded over plaintext is refused** (`RefusePlaintext`, `ForwardedPlaintextRefusal`): when the
  request's own peer is a trusted proxy (loopback included) that sent `X-Forwarded-Proto`, and the scheme the
  forwarded headers leave it with is not https, it is answered **403** ProblemDetails `Detail` `HTTPS_REQUIRED`,
  whatever the method, before routing, authentication or any endpoint, and never redirected: the request already
  crossed the network in plaintext, and the redirect to https is the edge proxy's job. A request with no
  `X-Forwarded-Proto` (a world server, a probe or the balance proxy calling the pod over cluster http, a local run) is
  served as before, and so is one from a peer that is not trusted, whose header is ignored as its `X-Forwarded-For`
  is. Unset, the refusal is on outside Development and off in it; `true` or `false` overrides that. An in-cluster
  caller that goes through the ingress over plain http is refused too: call the Service, or the ingress over https.
- The API sends `Strict-Transport-Security: max-age=31536000` (no `includeSubDomains`, no `preload`; not
  configurable) outside Development on a response to a request that arrived over https, a forwarded https request
  included, and never on cluster http; and `X-Content-Type-Options: nosniff` on every response
  ([API services](api-services.md#the-pipeline)).

```bash
Application__ForwardedHeaders__KnownNetworks__0=10.0.0.0/8
Application__ForwardedHeaders__KnownProxies__0=10.1.2.3
Application__ForwardedHeaders__ForwardLimit=1
Application__ForwardedHeaders__RefusePlaintext=true
```

The Helm chart passes `forwardedHeaders.knownProxies`, `forwardedHeaders.knownNetworks` and
`forwardedHeaders.forwardLimit` (empty lists and 1 by default). The chart has no ingress of its own, so fill
them in for whatever ingress fronts the service. `forwardedHeaders.refusePlaintext` renders
`Application__ForwardedHeaders__RefusePlaintext` only when set, so a release left without it (every release runs as
Production) refuses requests forwarded over plaintext. It is the kill switch: should the proxies stop passing the
edge's `X-Forwarded-Proto: https` and the API refuse every request, `--set forwardedHeaders.refusePlaintext=false`
turns the refusal off without a new image.

A caller with no peer address at all is refused with 400 on the endpoints that spend a login source budget
(login, registration, MFA verify, password change, starting an email change, MFA setup, token minting).

---

## REST API Rate Limiting

Section: `Application:RateLimiting`, read by every API service (#561)

| Key                             | Type | Default | Description |
|---------------------------------|------|---------|-------------|
| `Enabled`                       | bool | `true`  | When false, nothing is limited |
| `AnonymousPermitsPerMinute`     | int  | `60`    | Requests a minute per source for a caller that is not signed in |
| `AuthenticatedPermitsPerMinute` | int  | `300`   | Requests a minute per account for a caller with a valid access token or personal access token |
| `ClientAuthPermitsPerMinute`    | int  | `20`    | Identity: launcher sign-in requests (`client/auth`: code, token, refresh, revoke) a minute per source, on top of the above (#591) |
| `QueuePermitsPerMinute`         | int  | `30`    | Identity: a full world's queue check-ins and leaves (`/game/queue/status`, `/game/queue/leave`, #967), counted instead of the limits above, which those two calls are out of: a minute per credential identity knows (one it issued, or read current, until it expires), before the credential is read and past no gate of its source; and again per account after the read ([the queue](world-player-limit.md#the-queue)). The queue's refusals ask again within 2 s |
| `QueueUnknownReadsPerMinute`    | int  | `60`    | Identity: queue calls with a credential identity does not know, a minute per source, once that source has presented 30 credentials in a minute that were not current. Such reads also go two at a time per source (refused once 64 wait), whatever the failures; a known credential is never counted here |
| `QueueStrangerReadsInFlight`    | int  | `256`   | Identity: queue calls with a credential identity does not know, read at once in the whole process, whatever their sources: a bound on what floods from many addresses cost together, well above what re-learning the waiters' credentials after an identity restart needs. Past it a call is refused (429, asking again within 2 s) |
| `WorkloadPermitsPerMinute`      | int  | `16384` | Identity: requests a minute per authenticated game server on the game workload listener, every player's lease heartbeat included, counted instead of the limits above ([game server admission](steam-authentication-workloads.md)) |
| `ExemptSources`                 | string[] | `[]` | Sources exempt from every per-source limit, for load machines: IP addresses or networks in CIDR form. See [Exempt sources](#exempt-sources) below |

Every request counts, whatever the endpoint, in a sliding window of one minute in six segments, held in
memory: each API process counts the requests it serves, and each replica on its own. While one process runs
every service that is one budget; once the services run apart, a caller has one budget per service process
([API services](api-services.md#authentication-across-services)). A request with a valid access
token or personal access token is counted against its account, after the account has been revalidated;
any other, a request whose token is not valid included, against its source: the login budgets' rule, the
IPv4 address or the IPv6 /64, after the [forwarded headers](#rest-api-forwarded-headers) are applied.
Every caller with no peer address shares one partition. `/health` and `/alive` are never limited. The login
and registration budgets are separate and still apply.

A personal access token is looked up before the limiter, so it can be counted against its account, only on
an endpoint that requires authorization and only while limiting is enabled. Each source may fail that lookup
10 times a minute (a made-up or revoked token), with at most 2 of its lookups running at once; past either, its requests are counted as anonymous without the
lookup, so a flood of made-up tokens cannot force a database query per request. Authorization still answers
401 for any such request the limiter lets through.

A refused request gets 429 ProblemDetails with `Detail` `LOCKED` and a `Retry-After` header in seconds, the
same whichever partition refused it. `Retry-After` is a lower bound: the limiter's own hint when it gives
one, otherwise one segment (10 s), the soonest a permit can come back; a request sent then may still be
refused if the permits spent in older segments have not left the window yet. A refusal also increments the counter `avalon.api.rate_limit.rejections` (meter
`avalon-api`), tagged `partition=anonymous`, `partition=authenticated` or `partition=workload`.

The section is bound as `IOptions<RateLimitingConfig>` and validated at startup: a limit below `1` stops
the API, naming the setting.

```bash
Application__RateLimiting__AnonymousPermitsPerMinute=60
Application__RateLimiting__AuthenticatedPermitsPerMinute=300
Application__RateLimiting__ClientAuthPermitsPerMinute=20
```

The Helm chart passes `rateLimiting.enabled`, `rateLimiting.anonymousPermitsPerMinute`,
`rateLimiting.authenticatedPermitsPerMinute` and `rateLimiting.clientAuthPermitsPerMinute` (the last only to a
release that runs identity), each only when set, and `rateLimiting.exemptSources` (below); empty, the API's defaults apply. `WorkloadPermitsPerMinute`,
`QueuePermitsPerMinute`, `QueueUnknownReadsPerMinute` and `QueueStrangerReadsInFlight` have no chart value.

The launcher sign-in endpoints (`client/auth/*`, #591) also carry the named policy `client-auth`: a
separate sliding window per source (the same source rule), counted in addition to the limits above, so a
signed-in caller is held to it too. It answers with the same 429.

### Exempt sources

`ExemptSources` names the machines a load test runs from, so hundreds of bots behind one address are not refused as
one caller. A request whose source is listed (the address the limits count, after the
[forwarded headers](#rest-api-forwarded-headers)) skips every per-source limit: the anonymous partition, the
`client-auth` policy, the per-source failed-login budget (`MaxFailedLoginsPerSource`, which registration, MFA verify,
the current-password checks and starting an email change spend too) and the per-source account-creation cap.
Per-account and per-username limits still apply: a signed-in request from a listed source is counted against its
account, and each username keeps its failed-login budget and its lock.
[REST API authentication](api-authentication.md#rest-api-auth) has the details, the personal access token lookup an
exempt source makes among them.

Each entry is an address (`203.0.113.7`, that address only) or a network (`203.0.113.0/28`); an IPv4-mapped IPv6
entry is read as its IPv4 address. Startup refuses, naming the entry and why:
- an entry that does not read exactly as written: an IPv4 address must be four plain decimal parts (`10.1`,
  `010.0.0.5` and hex forms are refused, since the parser would read them as other addresses), and a network must
  have no address bits past its prefix (`10.1.0.5/16` is refused rather than widened to all of `10.1.0.0/16`);
- a network wider than **/24 (IPv4)** or **/64 (IPv6)**: an exempt range is a hole in every per-source limit, so it
  stays the size of a few machines;
- an entry that overlaps loopback, or a proxy `Application:ForwardedHeaders` trusts (`KnownProxies`,
  `KnownNetworks`): a trusted proxy forwards other callers, so exempting it would exempt everyone behind it.

List each load machine on its own (`/32`), and remove the entries once the run is over. Behind a proxy, the machine's
address is the one the API resolves only when that proxy is trusted in
[forwarded headers](#rest-api-forwarded-headers); an entry naming the proxy itself is refused.

```bash
Application__RateLimiting__ExemptSources__0=203.0.113.7/32
```

The Helm chart renders `rateLimiting.exemptSources` (empty by default) as indexed env into every release, since each
service process runs its own limiter.

---

## REST API Load-Test Accounts

Section: `Application:LoadTest`, read by identity

| Key           | Type | Default | Description |
|---------------|------|---------|-------------|
| `Enabled`     | bool | `false` | Turns on `POST` and `DELETE /admin/load-test/accounts`, which create and remove runs of load-test bot accounts ([API services](api-services.md#load-test-accounts)). Off, an admin's request to either gets the standard Not Found response (authorization still runs first) |
| `MaxAccounts` | int  | `5000`  | The most load-test accounts that may exist at once, across every run; a create that would pass it is refused with 409. At least 1 |

Bound as `IOptions<LoadTestOptions>` and validated at startup: a `MaxAccounts` below 1 stops identity, naming the
setting. Keep it off except where load tests run: the bots hold `Player | PTR`, so they can enter any world that
admits either.

```bash
Application__LoadTest__Enabled=true
Application__LoadTest__MaxAccounts=5000
```

The Helm chart renders `loadTest.enabled` and `loadTest.maxAccounts` into a release that runs identity, and into no
other, each only when set (empty, the defaults above apply); a `maxAccounts` that is not a whole number of at least 1
refuses to render.

---

## REST API Game Client Version

Section: `Application:GameWorkloads`, read by identity (#949)

| Key | Type | Default | Description |
|-----|------|---------|-------------|
| `MinClientVersion` | string | `appsettings.json`'s | The oldest client version game sign-in (`POST /client/auth/provider-attempts`) and world allocation (the world list and join tickets) accept, as `major.minor.patch`. A client stating a version at or above it is accepted; one below it, or whose version is not three whole numbers (digits and two dots, nothing else), is answered 400 `UNSUPPORTED_PROTOCOL` at sign-in, and a game context naming it lists no world and is refused a join ticket (400 `UNSUPPORTED_PROTOCOL` at issue, and `UNSUPPORTED_PROTOCOL` when the world redeems one issued before, which the world answers `UnsupportedClient`, #1053). Before #1053 both were `WORLD_UNAVAILABLE`, which reads as "try later". A world's own `MinVersion` is checked too, at the same doors: see [world refusals](api-authentication.md#world-refusals) |

The code supplies no value: the API's `appsettings.json` holds the default, 0.4.0 since #967 (the first client that
says goodbye, `CMSG_LEAVE_WORLD`; it was 0.3.0), so a local run needs nothing, and a deployment overrides it. Validated at startup: a value missing, or not three whole numbers with major and minor at most
255 and patch at most 65535, stops identity, naming the setting.

```bash
Application__GameWorkloads__MinClientVersion=0.4.0
```

**A floor, not one version.** A client release at or above the floor needs no services deploy, so a client can ship
before the services. Raising the floor is a deploy (Helm `gameAdmission.minClientVersion`, rendered into a release that
runs identity and into no other, only when set; a value that is not `major.minor.patch` refuses to render). From then
on an older client is refused at sign-in, and a context it signed in with before lists no world and gets no join ticket;
a player already in a world stays there until the next join. The client's own version is what it is, compiled into it;
the tools that sign in as a client (`tools/Avalon.LoadTest`, `tools/Avalon.LocalDev`) state the one in
`tools/Shared/ToolClientVersion.cs`.

The world server has no such setting: its version handshake compares against the world's own `MinVersion` (the auth
`Worlds` row) alone ([character login flow](character-login-flow.md#sworldhandshakepacket)).

---

## REST API World Places

Section: `Application:WorldPlaces`, read by identity (#967, [world player limit](world-player-limit.md)).

| Key | Type | Default | Description |
|-----|------|---------|-------------|
| `HeldPlaceSeconds` | int | `90` | How long a player whose connection dropped keeps their place on the world ([the held place](world-player-limit.md#the-held-place)), from 1 to 3600. A session that ended any other way releases its place at once |
| `UnclaimedPlaceMinutes` | int | `15` | How long join tickets alone may keep a place no session claims, from when a ticket took it or a session's end left it until a session's activation or heartbeat claims it again ([places](world-player-limit.md#places)); past it a further ticket goes through the capacity step as a newcomer's. From 1 to 1440, and `UnclaimedPlaceMinutes` × 60 at least `HeldPlaceSeconds` + 60, so a dropped player's held place is never swept past the horizon (which would lock the account out): startup refuses less, naming both settings |

| `QueueCapacity` | int | `5000` | How many accounts may wait in a full world's line ([the queue](world-player-limit.md#the-queue)), from 1 to 100,000; a join that would queue past it is answered 503 `WORLD_FULL` |
| `FrontCheckInSeconds` | int | `5` | How often a waiter in the first 10 positions is told to check in, from 1 to 300 |
| `FrontTimeoutSeconds` | int | `15` | How long a waiter in the first 10 positions stays in the line without checking in, from 1 to 900 |
| `BackCheckInSeconds` | int | `15` | How often a waiter further back is told to check in, from 1 to 300 |
| `BackTimeoutSeconds` | int | `45` | How long a waiter further back stays in the line without checking in, from 1 to 900 |
| `TurnWindowSeconds` | int | `45` | How long a waiter's turn holds its place for the join that follows, from 5 to 300; unused, the turn expires and the next in line takes it |
| `PausedTurnMinutes` | int | `30` | How long after it was given an unused turn is kept at most while the world is not available (a stop, a maintenance cutoff): each check-in then restarts its window, never past this, from 1 to 1440, and at least `TurnWindowSeconds` (startup refuses less) |

Validated at startup: a value out of its range stops identity, naming the setting, and so does a timeout not above its
interval (`FrontTimeoutSeconds` must exceed `FrontCheckInSeconds`, and `BackTimeoutSeconds` `BackCheckInSeconds`), so a
waiter that checks in when told is never removed for it. The first 10 positions are a constant
(`WorldPlacesConfiguration.FrontPositions`), not a setting. The chart has no value for the section: a chart
deployment runs the defaults.

```bash
Application__WorldPlaces__HeldPlaceSeconds=90
Application__WorldPlaces__UnclaimedPlaceMinutes=15
Application__WorldPlaces__QueueCapacity=5000
Application__WorldPlaces__TurnWindowSeconds=45
```

---

## REST API Email

Section: `Application:Email`, read by identity (#510)

| Key               | Type   | Default                                   | Description |
|-------------------|--------|-------------------------------------------|-------------|
| `Sender`          | enum   | `None`                                    | `None`, `Pickup` or `Resend`. Which email sender the API uses |
| `PickupDirectory` | string | `avalon-mail` under `Environment.SpecialFolder.LocalApplicationData` | Where `Pickup` writes its `.eml` files; created when missing, with mode 0700 on Unix |
| `From`            | string | none                                      | The address every email is sent from. Required, as a bare address (`noreply@example.com`, no display name), when `Sender` is `Pickup` or `Resend` |
| `FromName`        | string | none                                      | `Resend`: the display name of the `From` header; no control characters, `<`, `>` or `"` |
| `ResendApiKey`    | string | none                                      | `Resend`: its server API key, required, without whitespace. A secret: never logged; Helm reads it from `email.existingSecret` (key `email.resendApiKeyKey`, default `resend-api-key`) |
| `VerificationSiteOrigin` | string | none                               | The website origin the verification links (and the email-change confirm link) open: an HTTPS origin with no path, query, fragment or user info (in Development an http loopback origin too). Unset, current-address verification is off |
| `VerificationCooldownSeconds` | int | `60`                              | The least time between two verification emails to one account |
| `MaxVerificationSendsPerAccount` | int | `5`                            | Verification emails one account may request an hour |
| `MaxVerificationSendsPerSource` | int | `20`                            | Verification emails one source may request an hour |

Email change (`POST /account/email/change` and `/account/email/confirm`) is on only while a sender is
configured:

- `None`, the default, registers no sender. Both endpoints answer 501 "Email change is unavailable until
  email delivery exists".
- `Pickup` writes each email as an RFC 5322 `.eml` file (plain text, UTF-8) into `PickupDirectory`, which
  any mail client opens. Nothing leaves the machine. The files hold the confirm tokens, so it is
  **Development only**.
- `Resend` sends each email once through Resend's HTTP API, plain text, with a 30 s timeout and no retry: a send
  whose outcome is unknown is never repeated.

Current-address verification (`GET`, `POST /account/email/verification` and `POST /account/email/verification/confirm`)
needs a sender and `VerificationSiteOrigin`; without either, a request for a verification email answers 501. A
verification link lasts 30 minutes; a request within the cooldown, or past either hourly budget, is answered 429
`LOCKED`.

With a sender, starting a change sends the confirm token to the new address and a notice with no token to
the old one, and answers 202 with no body. If the confirmation cannot be sent, the pending change is
deleted and the answer is 503 "Email could not be sent"; a retry starts afresh. A notice that cannot be
sent is logged at Warning and the change still starts. Sender failures are logged by exception type and
recipient domain only, never the subject, body or token.

Sending is budgeted under `Application:Authentication` (#510 review). The slots are taken just before
the send, after every other check, and are never given back. Past either budget the answer is 429
`LOCKED`, and nothing is stored or sent. A new start whose confirmation is sent also voids the account's earlier pending change, so
only the latest token confirms. Each email is sent with its own 30 s timeout, never the request's token. The per-address send budget can be spent by any accounts, so three accounts can block an address as a change target for the window; account creation is capped per source, which keeps the impact small.

| Key                             | Type | Default | Description |
|---------------------------------|------|---------|-------------|
| `MaxEmailChangeSendsPerAccount` | int  | `3`     | Confirmations one account may have sent per window |
| `MaxEmailChangeSendsPerAddress` | int  | `3`     | Confirmations sent to one new address, from every account, per window |
| `EmailChangeSendWindowMinutes`  | int  | `60`    | The window, fixed from the first send |

- Startup refuses, naming the setting:
  - any of the three send-budget values above below 1, or any of the three verification values;
  - a `VerificationSiteOrigin` that is not such an origin;
  - `Sender` `Pickup` outside Development (`Application:Email:Sender`);
  - `Sender` `Pickup` or `Resend` with a missing or invalid `From` (`Application:Email:From`);
  - `Sender` `Resend` without a valid `ResendApiKey`, or with a `FromName` it refuses.
- At startup the API logs the sender and whether email change is on.

```bash
# Development only
dotnet user-secrets set "Application:Email:Sender" "Pickup" --project src/Server/Avalon.Api
dotnet user-secrets set "Application:Email:From" "noreply@avalon.monster" --project src/Server/Avalon.Api
```

The Helm chart renders `email` only into a release that runs identity: `email.sender` (`None` or `Resend`; it
refuses `Pickup`), `email.from`, `email.fromName`, `email.verificationSiteOrigin`, the three verification values,
and, with `Resend`, the key's Secret reference, which it requires together with `from` and `verificationSiteOrigin`.

---

## REST API Personal Access Tokens

The `Authorization: Avalon avp_...` scheme takes no configuration and there is no shared secret. Each
token belongs to one account and is minted by identity; only its SHA-256 hash is stored, and
`AvalonAuthenticationHandler` (`Avalon.Api.Hosting`) looks it up per request in every API service. See [Security — Session Management](security-session-management.md#rest-api-authentication).

---

## Balance Service

The balance service (`Avalon.Balance.Service`) is reached only from inside the cluster, by the API's worlds service.
Both sides hold the same shared secret.

**Service** (`Balance`, as `Balance__<Name>` in the environment):

| Setting | Default | Meaning |
|---------|---------|---------|
| `SharedSecret` | none, required | The value callers send in `X-Balance-Secret`; at least 32 characters, else the service refuses to start. `/health` and `/alive` do not check it |
| `GitHubToken` | empty | A fine-grained token for exports; without it `POST /exports` answers 503. Never logged |
| `Repository` | `WoozChucky/Avalon.Server` | The repository exports open their draft pull request in |
| `MaxQueued` | 3 | Runs waiting behind the running one; one more gets 429 |
| `MaxRunsPerRow` | 1000 | The most `runsPerRow` a request may ask for |
| `MaxOverrides` | 500 | The most override keys a request may carry |
| `ResultTtl` | `01:00:00` | How long a finished run is kept before it answers 404 |
| `MaxRetainedFinished` | 100 | Finished runs kept; past this the oldest goes, whatever its age |
| `RunWorker` | `true` | False builds the worker paused, nothing drains the queue. A test seam |

Exports branch from the commit in the assembly's informational version (`+<sha>`), which CI sets with
`-p:SourceRevisionId="$(git rev-parse HEAD)"` (the checked-out commit; `github.sha` is main's head on a manual release); a build without it answers exports with 503.

**API** (`Application:Balance`, read by the worlds service):

| Setting | Meaning |
|---------|---------|
| `Url` | The service's in-cluster address, e.g. `http://avalon-balance:8080` |
| `SharedSecret` | Sent as `X-Balance-Secret`; the same value as the service's `Balance:SharedSecret` |

Both are needed: with either empty the admin `/balance/*` endpoints answer 503 and nothing else changes. In the
Helm charts the secret is the key `balance-shared-secret` of the Secret, for both charts; the api chart renders the
secret's reference and, only when set, `balance.url` as `Application__Balance__Url`, both only into a release that runs
worlds.

---

## Applying Configuration at Startup

These configuration classes (`GameConfiguration`, `RegenConfiguration`,
and `HostingConfiguration`) use:

1. A property with a data annotation (`[Required]`, `[Range(...)]`, `[RegularExpression(...)]`).
2. `services.AddOptions<TConfig>().BindConfiguration(section).ValidateDataAnnotations().ValidateOnStart()` in the appropriate DI extension method.
3. `IOptions<TConfig>` injection in the consuming class.

Example for `HostingConfiguration`:

```csharp
// In IServiceCollection extension:
services.AddOptions<HostingConfiguration>()
    .BindConfiguration("Hosting")
    .ValidateDataAnnotations()
    .ValidateOnStart();

// In handler:
public class PacketSettings(IOptions<HostingConfiguration> hostingConfig)
{
    public int MaxInboundFrameSize { get; } = hostingConfig.Value.MaxInboundFrameSize;
}
```

---

## Environment-Specific Overrides

Use `appsettings.{Environment}.json` (e.g. `appsettings.Production.json`) to override defaults per environment without changing the base file. Sensitive values (database passwords, the REST API's JWT signing key) must come from environment variables, user-secrets or a secrets manager, not committed files.

```bash
# Environment variable override syntax (.NET):
Application__GameWorkloads__MinClientVersion=1.5.0
Application__Authentication__MaxFailedLoginAttempts=10
Application__Authentication__SigningKey=<from-vault>
```

---

## Log Levels

Every host builds its Serilog logger in `AddCustomLogging` at a minimum of Debug, then reads
`Serilog` from configuration. `AddSerilog` passes every level through to Serilog, so Serilog's
minimum decides what is written, whatever `Logging:LogLevel` says (the API's `Logging:LogLevel`, Information with
`Microsoft.AspNetCore` at Warning, reaches only the OpenTelemetry log exporter).

The API runs at **Information** outside Development (#1051): its `appsettings.json` sets
`Serilog:MinimumLevel:Default` to `Information`, and its `appsettings.Development.json` sets it back to `Debug` for a
local run. Before, production identity kept the Debug minimum and wrote three Debug lines for every game-server request,
one pair of authentications and one authorization per lease heartbeat (63,000 lines in four minutes with about 1,300
players): the workload scheme's handler logs under its own type (`Avalon.Api.Identity.Authentication.GameServerAuthHandler`)
and the authorization under `Microsoft.AspNetCore.Authorization.DefaultAuthorizationService`, which the
`Microsoft.AspNetCore.Authentication` override below never matched (`ApiLogLevelShould`). Each request still writes
its one `RequestLoggingMiddleware` line at Information, except a successful lease heartbeat
(`POST /internal/game/sessions/heartbeat` answered 2xx), which identity names in `RequestLoggingOptions.QuietOnSuccess`
and which is written at Debug: one per player every 15 seconds, about 87 lines a second with 1,300 players, whose
count and latency the `http.server.request.duration` metric already carries. A heartbeat that fails, and every other
`/internal/game` route, stays at Information (`WorkloadRequestLogShould`), as does a request an exception escaped from:
the exception handler runs outside the request log, so its status still reads 200 there, and it is written as
`HTTP {Method} {Path}{Query} failed with an exception in {Elapsed} ms` instead. A cancellation because the caller hung
up is not a failure: that request is logged as before, so a heartbeat stays at Debug and a probe silent. Game authentication's own line
(`Game authentication {Operation} responded {StatusCode} with {ErrorCode}`) is not written for a context refresh
answered 200 with no error, which only repeats the request line; every other answer, and every other operation's, is.
The environment brings the Debug
lines back (`Serilog__MinimumLevel__Default=Debug`); the API chart has no value for it, unlike the world chart's
`logging.minimumLevel`.

The hosts leave out lines that only repeat:

- The API's `appsettings.json` raises to Warning `Microsoft.Extensions.Http` and `System.Net.Http.HttpClient` (the
  `HttpClient` factory's handler cleanup, a pair every ten seconds once a named client's handler has expired, and the
  per-request lines of every outgoing request), `Microsoft.AspNetCore.Hosting.Diagnostics` and
  `Microsoft.AspNetCore.Routing` (the framework's own lines for each request, which `RequestLoggingMiddleware`'s one
  line already covers) and `Microsoft.Extensions.Diagnostics.HealthChecks` (each probe's check run), and to
  Information `Microsoft.AspNetCore.Server.Kestrel` (each connection's open and close) and
  `Microsoft.AspNetCore.Authentication` (a request without a token; a token that fails validation stays an
  Information line). `RequestLoggingMiddleware` leaves out a health probe (`/health`, `/alive`) that answered 200; one
  that failed is logged like any request.
- The world server logs a TCP connection that closed without sending a byte, which is what a load
  balancer's or the kubelet's TCP probe does every few seconds, at Trace, below its Information minimum (#528): its
  disconnect, and on a proxy-protocol listener the dropped connection from the trusted proxy.
- The balance service has no Serilog; its `appsettings.json` sets `Logging:LogLevel` to Information with
  `Microsoft.AspNetCore` at Warning, so its probes write nothing.

Any of these categories can be lowered again through the environment, for example
`Serilog__MinimumLevel__Override__Microsoft.AspNetCore.Routing=Debug`.

The world server runs at **Information** (#819): its `appsettings.json` sets
`Serilog:MinimumLevel:Default` to `Information`, so its Debug lines are not written. They include the
combat path's routine lines, which run on the tick many times a second in a busy instance: every hit
on a character, every character and creature death, and every cast refused for its cost, interrupted
by movement or dropped because its caster left. Warnings and errors are unchanged. To see the Debug
lines again, lower the minimum through the environment:

```bash
Serilog__MinimumLevel__Default=Debug
```

On Kubernetes, set it through the world chart (#834): `logging.minimumLevel` (one of Verbose, Debug, Information,
Warning, Error, Fatal; empty keeps the default) and `logging.overrides`, a map from logging category to level that
renders `Serilog__MinimumLevel__Override__<category>`. One category can be lowered alone that way (for the combat
lines, `Avalon.World.Entities.CharacterEntity`, `Avalon.World.Abilities.InstanceAbilityCastSystem` and
`Avalon.World.Scripts.Creatures.CreatureCombatScript`). The chart refuses an unknown level.

---

## Database Logging

Two rules hold in the API and the world server (#558):

- **Sensitive data logging is on only in Development.** It puts every command's parameter values
  (password verifiers, token hashes, MFA secrets on the auth database) in the logs. It is not a
  setting: `AddAvalonDatabases` sets `DatabaseConfiguration.EnableSensitiveDataLogging` from the
  host environment and overwrites whatever configuration says, so no configuration or Helm value
  can turn it on outside Development. The API's per-world contexts (`ConfiguredWorldDbContextFactory`)
  apply the same rule, `SensitiveDataLoggingAllowed`. A container with no `IHostEnvironment`, and the
  design-time factories used by `dotnet ef`, get it off.
- **Every `Microsoft.EntityFrameworkCore` category logs at Warning and above**, for every logging
  provider: Serilog (a minimum-level override in `AddCustomLogging`) and any other, such as the
  OpenTelemetry log exporter (a `Microsoft.Extensions.Logging` filter rule, general and again by
  provider name for `Serilog` and `OpenTelemetry`, so a provider's own `Default` level cannot lift
  it). To see the command log again in Development, raise the category per provider, and in
  Serilog, for example in an `appsettings.Development.json` next to the host:

```json
{
    "Logging": {
        "Serilog": { "LogLevel": { "Microsoft.EntityFrameworkCore.Database.Command": "Information" } },
        "OpenTelemetry": { "LogLevel": { "Microsoft.EntityFrameworkCore.Database.Command": "Information" } }
    },
    "Serilog": { "MinimumLevel": { "Override": { "Microsoft.EntityFrameworkCore.Database.Command": "Information" } } }
}
```

---

## Startup Validation

These configuration classes (`GameConfiguration`, `RegenConfiguration`,
`HostingConfiguration`, `WorldHostingSecurity`, and
`CacheConfiguration` in the API and world hosts) opt into startup validation to fail fast on misconfiguration:

```csharp
.ValidateDataAnnotations()
.ValidateOnStart()
```

`DatabaseConfiguration` is validated at startup too, but by `DatabaseConnectionsValidation`
(`ValidateDatabasesOnStart` in `Avalon.Database`) rather than by annotations, because the databases a
host needs differ: the world server needs `Database:Auth:ConnectionString`,
`Database:Characters:ConnectionString` and `Database:World:ConnectionString`, and the REST API
`Database:Auth:ConnectionString`. An API process that reads a world database then checks `Database:Worlds` right
after these checks, in `ApiStartup` (`WorldDatabaseSettings`, see [REST API Worlds](#rest-api-worlds)), rather than as an
options validation, because OpenAPI generation starts the host with no world configured. The message
names the missing or malformed setting.

This causes the application to throw an `OptionsValidationException` at startup rather than at runtime when the missing/invalid value is first accessed.

Each host runs these checks itself, right after building the host and before its migrations and
its cache connection (`WorldStartup`, `ApiStartup`), because `ValidateOnStart` alone
would run them only when the host starts, after that work had already failed on the missing value.
The API skips them, with the migrations, when `AVALON_OPENAPI_GENERATION_ONLY` is set.

The REST API's `Application:*` settings are bound directly, by the services that read them, rather than through
`IOptions<T>`, and do not use `ValidateOnStart`, except `Application:Cache`, bound as `IOptions<CacheConfiguration>` in
a process whose services need Redis and validated at startup like the servers' `Cache`, `Application:RateLimiting`,
bound only as `IOptions<RateLimitingConfig>` and validated the same way (see
[REST API Rate Limiting](#rest-api-rate-limiting)), and identity's `Application:LoadTest` and
`Application:GameWorkloads:MinClientVersion`, the worlds service's
`Application:Templates` and commerce's `Application:Commerce`, validated the same way. The rest are checked by hand while the host is built: in every
process `Application:Services` (`ApiServiceSelection`), the token keys (`JwtKeys.Create` in
`AvalonApiHost.CreateBuilder`, see [REST API JWT Signing Key](#rest-api-jwt-signing-key)) and the forwarded-headers entries
(`ForwardedHeadersSetup.BuildOptions` in `AddApiHosting`); in identity the login limits
(`LoginLimitsValidation.Validate`), the account-creation cap, the email-change send caps and the email sender
(`AddIdentity`, `AddEmail`); in worlds the public site URL (`PublicSiteSettings.Create`). Each check throws
`InvalidOperationException`, and its message names the setting.
