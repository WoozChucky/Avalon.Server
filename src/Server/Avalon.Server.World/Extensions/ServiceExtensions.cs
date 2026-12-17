using Avalon.Combat;
using Avalon.Common.Telemetry;
using Avalon.Configuration;
using Avalon.Database;
using Avalon.Database.Auth.Extensions;
using Avalon.Database.Auth.Repositories;
using Avalon.Database.Character.Extensions;
using Avalon.Database.Extensions;
using Avalon.Database.World.Extensions;
using Avalon.Hosting.Networking;
using Avalon.Infrastructure.Extensions;
using Avalon.Infrastructure.GameAuth;
using Avalon.Infrastructure.WorldMaintenance;
using Avalon.World;
using Avalon.World.Auras;
using Avalon.World.Characters;
using Avalon.World.Chat;
using Avalon.World.ChunkLayouts;
using Avalon.World.Configuration;
using Avalon.World.Doodads;
using Avalon.World.Entities;
using Avalon.World.GameAuth;
using Avalon.World.Inventory;
using Avalon.World.Items;
using Avalon.World.Loot;
using Avalon.World.Maintenance;
using Avalon.World.Maps;
using Avalon.World.Parties;
using Avalon.World.Persistence;
using Avalon.World.Presence;
using Avalon.World.Public.Combat;
using Avalon.World.Pvp;
using Avalon.World.Quests;
using Avalon.World.Reload;
using Avalon.World.Respawn;
using Avalon.World.Scripts;
using Avalon.World.Scripts.Abstractions;
using Avalon.World.Social;
using Avalon.World.Threading;
using Avalon.World.Trading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Avalon.Server.World.Extensions;

public static class ServiceExtensions
{
    public static IServiceCollection AddWorldServices(this IServiceCollection services)
    {
        services.AddOptions<WorldHostingSecurity>().BindConfiguration("Hosting:Security")
            .Validate(s => !string.IsNullOrWhiteSpace(s.CertificatePath) && !string.IsNullOrWhiteSpace(s.KeyPath) && !string.IsNullOrWhiteSpace(s.CaCertificatePath),
                "The world TLS certificate, its key and the Avalon CA certificate are required.").ValidateOnStart();
        services.AddOptions<GameAdmissionOptions>().BindConfiguration(GameAdmissionOptions.Section)
            .PostConfigure<IConfiguration>((admission, config) => admission.WorldId = ushort.TryParse(config["Game:WorldId"], out ushort id) ? id : (ushort)0)
            .Validate(a => a.IsValid(), "World admission requires a fixed HTTPS API origin, server identity, workload certificate and key.").ValidateOnStart();
        // The per-source budget on admissions (#1052): World:Admission:MaxInFlightPerSource, MaxInFlightPerIPv6Block,
        // MaxPerSourcePerMinute, MaxPerIPv6BlockPerMinute and ExemptSources.
        services.AddOptions<AdmissionSourceOptions>().BindConfiguration(AdmissionSourceOptions.Section)
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<IValidateOptions<AdmissionSourceOptions>, AdmissionSourceValidation>();
        services.AddSingleton(sp => new AdmissionSourceBudget(
            sp.GetRequiredService<IOptions<AdmissionSourceOptions>>().Value, sp.GetRequiredService<TimeProvider>()));
        // The Avalon CA holder is keyed so the world's API trust can read the same instance.
        services.AddKeyedSingleton("world-tls", (sp, _) =>
        {
            WorldHostingSecurity security = sp.GetRequiredService<IOptions<WorldHostingSecurity>>().Value;
            return ReloadingCertificate.Load(security.CertificatePath, security.KeyPath, sp.GetRequiredService<ILoggerFactory>().CreateLogger<ReloadingCertificate>(),
                sp.GetRequiredService<TimeProvider>(), ReloadingCertificateDefaults.PollInterval);
        });
        services.AddKeyedSingleton("avalon-ca", (sp, _) =>
            ReloadingCertificate.Load(sp.GetRequiredService<IOptions<WorldHostingSecurity>>().Value.CaCertificatePath, null,
                sp.GetRequiredService<ILoggerFactory>().CreateLogger<ReloadingCertificate>(),
                sp.GetRequiredService<TimeProvider>(), ReloadingCertificateDefaults.PollInterval));
        services.AddSingleton(sp => new WorldTlsTransport(
            sp.GetRequiredKeyedService<ReloadingCertificate>("world-tls"), sp.GetRequiredKeyedService<ReloadingCertificate>("avalon-ca")));
        services.AddKeyedSingleton("workload-client", (sp, _) =>
        {
            GameAdmissionOptions admission = sp.GetRequiredService<IOptions<GameAdmissionOptions>>().Value;
            return ReloadingCertificate.Load(admission.ClientCertificatePath, admission.ClientKeyPath,
                sp.GetRequiredService<ILoggerFactory>().CreateLogger<ReloadingCertificate>(),
                sp.GetRequiredService<TimeProvider>(), ReloadingCertificateDefaults.PollInterval);
        });
        services.AddHttpClient("AvalonGameWorkload").ConfigurePrimaryHttpMessageHandler(sp =>
            new WorkloadHttpHandler(sp.GetRequiredKeyedService<ReloadingCertificate>("workload-client"),
                new ApiCertificateTrust(sp.GetRequiredKeyedService<ReloadingCertificate>("avalon-ca"), sp.GetRequiredService<TimeProvider>()),
                sp.GetRequiredService<TimeProvider>())).RemoveAllLoggers();
        // The game layer's packets, which WorldServer dispatches itself, so PacketManager does not warn about them.
        services.AddSingleton<IPacketHandlerLayer, GamePacketHandlerLayer>();
        services.AddSingleton<IGameAdmissionClient>(sp => new GameAdmissionClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("AvalonGameWorkload"),
            sp.GetRequiredService<IOptions<GameAdmissionOptions>>().Value, sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<GameAdmissionClient>>()));
        services
            .AddOptions<GameConfiguration>()
            .BindConfiguration("Game")
            .PostConfigure<IConfiguration>((gameConfig, config) =>
            {
                gameConfig.WorldId =
                    config.GetSection("Game:WorldId").Value ??
                    throw new InvalidOperationException("WorldId is not set in configuration.");
            })
            .ValidateDataAnnotations()
            .ValidateOnStart();
        // #1002: a tick CPU this machine cannot give the tick stops the start.
        services.AddSingleton<IValidateOptions<GameConfiguration>>(new TickThreadCpuValidation(LinuxCpuAffinity.Instance));
        // #710: a quest reset setting out of range stops the start.
        services.AddSingleton<IValidateOptions<GameConfiguration>>(new QuestResetValidation());
        // #1179: rarity odds that cannot be drawn, or a sell factor below 1, stop the start.
        services.AddSingleton<IValidateOptions<GameConfiguration>>(new ItemConfigurationValidation());
        // #1181: a talent refund price setting above the gold cap stops the start.
        services.AddSingleton<IValidateOptions<GameConfiguration>>(new TalentConfigurationValidation());
        // #1267: an input catch-up shorter than one step or longer than 2 seconds stops the start.
        services.AddSingleton<IValidateOptions<GameConfiguration>>(new MovementConfigurationValidation());

        // The send threads and the session layer (#875): Network:SendThreads, MaxPendingBytes, MaxWriteStall,
        // PacketEncryption. And the receive queue's depth cap (#927): MaxReceiveQueueDepth.
        services
            .AddOptions<NetworkConfiguration>()
            .BindConfiguration(NetworkConfiguration.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton(sp => new NetworkSendScheduler(
            sp.GetRequiredService<IOptions<NetworkConfiguration>>().Value,
            sp.GetRequiredService<ILoggerFactory>(),
            sp.GetRequiredService<TimeProvider>(),
            new NetworkSendMetrics(DiagnosticsConfig.World.Meter)));
        // The world's tick count (#1066), the send threads' own, so the instances' broadcasts and the pings read one count.
        services.AddSingleton(sp => sp.GetRequiredService<NetworkSendScheduler>().Ticks);
        services.AddSingleton(sp => new ReceiveQueueLimit(
            sp.GetRequiredService<IOptions<NetworkConfiguration>>().Value.MaxReceiveQueueDepth,
            DiagnosticsConfig.World.Meter));

        services
            .AddOptions<RegenConfiguration>()
            .BindConfiguration("Regen")
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // The restart drain (#768), and the host stop timeout that covers it.
        services.AddWorldShutdown();

        services
            .AddAuthDatabase() //TODO: World should not depend on Auth database
            .AddCharacterDatabase()
            .AddWorldDatabase()
            .ValidateDatabasesOnStart(DatabaseConnections.Auth | DatabaseConnections.Characters | DatabaseConnections.World)
            .AddCache()
            .AddWorldMaintenanceControl();

        // The tick-thread assertion (#639): WorldServer binds its tick thread to it, and the world, the registry, the party
        // service, who is online and every ignore list check it before changing what only the tick may change.
        services.AddSingleton<TickThreadGuard>();
        // The admin view's presence (#639): WorldServer captures it on the tick, PresenceSnapshotService writes it to Redis.
        services.AddSingleton<PresenceCapture>();
        services.AddSingleton<IWorld, Avalon.World.World>();
        services.AddSingleton<IWorldEntryGate>(sp => new WorldEntryGate(
            sp.GetRequiredService<IOptions<GameConfiguration>>().Value.WorldId,
            sp.GetRequiredService<IWorldMaintenanceRepository>(),
            sp.GetRequiredService<IAccountRepository>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<WorldEntryGate>>()));
        // The world's own ceiling on admitted accounts (#967), from Game:PlayerLimit; checked in the admission work, off
        // the tick. Built at startup (WorldStartup.PrepareAsync), when it logs the limit it was given.
        services.AddSingleton(sp => new WorldBackstop(
            sp.GetRequiredService<IOptions<GameConfiguration>>().Value,
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<WorldBackstop>>()));
        services.AddSingleton(sp => new WorldMaintenanceCoordinator(
            sp.GetRequiredService<IOptions<GameConfiguration>>().Value.WorldId,
            sp.GetRequiredService<IWorldMaintenanceRepository>(),
            sp.GetRequiredService<ICharacterSaver>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<WorldMaintenanceCoordinator>>(),
            sp.GetRequiredService<IOptions<WorldShutdownConfiguration>>(),
            sp.GetService<TickThreadGuard>()));
        services.AddSingleton<IAvalonMapManager, AvalonMapManager>();
        services.AddSingleton<IScriptManager, ScriptManager>();
        services.AddSingleton<ICreatureSpawner, CreatureSpawner>();
        services.AddSingleton<IChunkLibrary, ChunkLibrary>();
        services.AddSingleton<IItemIdAllocator, ItemIdAllocator>();
        services.AddSingleton<ICharacterEconomy, CharacterEconomy>();

        // Loot (issue #460). One clock for the allocator's free-for-all time and the pickup check.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ILootRandom>(new LootRandom(Random.Shared));
        // #506: every combat roll (dodge, crit, block, weapon, creature swing) goes through this.
        services.AddSingleton<ICombatRandom>(new CombatRandom(Random.Shared));
        services.AddSingleton<ILootRoller, LootRoller>();
        // #1179: every copy of an item is made through this, and rolls the modifiers its template links as it is made.
        services.AddSingleton<IItemRoller, ItemRoller>();
        services.AddSingleton<ILootAllocator, PartyLootAllocator>();
        services.AddSingleton<ICharacterSaver, CharacterSaver>();
        services.AddSingleton<ICharacterSaveScheduler, CharacterSaveScheduler>();
        // The character select's own queue, with the database lane's capacity, beside the static one character create
        // and delete use; counted as lane "select" on world.work.refusals (#1050).
        services.AddSingleton<IWorldDatabaseWork>(new WorldDatabaseWork(lane: "select"));
        // Every map's scenery ring file, read as the World loads at start-up; one that does not read stops the start (#1110).
        services.AddSingleton<ISceneryCatalog>(_ => SceneryCatalog.Load(Path.Combine(AppContext.BaseDirectory, "Maps")));
        services.AddSingleton<PredefinedChunkLayoutSource>();
        services.AddSingleton<ProceduralChunkLayoutSource>();
        services.AddSingleton<IChunkLayoutSourceResolver, ChunkLayoutSourceResolver>();
        services.AddSingleton<IChunkLayoutNavmeshBuilder, ChunkLayoutNavmeshBuilder>();
        services.AddSingleton<ICreaturePlacementService, CreaturePlacementService>();
        services.AddSingleton<IPortalPlacementService, PortalPlacementService>();
        services.AddSingleton<IDoodadPlacementService, DoodadPlacementService>();
        services.AddSingleton<IChunkLayoutInstanceFactory, ChunkLayoutInstanceFactory>();
        // Scripting
        services.AddScriptHotReload();
        services.AddSingleton<IScriptDatabase, ScriptDatabase>();

        // The daily, weekly and monthly quest reset clock (#710), advanced once per tick.
        services.AddSingleton(sp => new QuestResetClock(
            sp.GetRequiredService<IOptions<GameConfiguration>>().Value.QuestResets, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<QuestService>();

        // Vendor quest gates (#432), met over each character's quest log (#433).
        services.AddSingleton<IQuestProgress, QuestProgress>();

        services.AddSingleton<IRespawnTargetResolver, RespawnTargetResolver>();
        services.AddSingleton(sp => new TownReturn(
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<TownReturn>(),
            sp.GetRequiredService<IWorld>(),
            sp.GetRequiredService<IRespawnTargetResolver>()));

        // Item use: the teleport, the toolbox the item use context reaches through, and the request flow.
        services.AddSingleton<MapTeleport>();
        services.AddSingleton<ItemUseTools>();
        services.AddSingleton<ItemUseService>();
        services.AddSingleton<AuraScripts>();

        // Doodads: their scripts, built once per type, and who may see and use each one, asked by every instance's view
        // decisions (with the scripts, so a CanSee is never silently skipped, and the reset clock, so a gate on a
        // repeatable quest follows its availability).
        services.AddSingleton<DoodadScripts>();
        services.AddSingleton(sp => new DoodadVisibility(
            sp.GetRequiredService<DoodadScripts>(), sp.GetRequiredService<QuestResetClock>()));

        // Doodad use: the interact handler hands it a doodad's CMSG_INTERACT, and every instance's doodad casts and
        // respawns answer to it (MapInstance reads it with GetService).
        services.AddSingleton<DoodadUseService>();

        // Combat (Phase D): V1 uses default CombatConfig values. EncounterRegistry +
        // CombatService are constructed per MapInstance, not registered as singletons.
        services.AddSingleton<CombatConfig>();

        // Chat commands
        services.AddSingleton<ICommand, ReloadCommand>();
        services.AddSingleton<ICommand, GodModeCommand>();
        services.AddSingleton<ICommand, SpeedCommand>();
        services.AddSingleton<GmSpawns>();
        services.AddSingleton<ICommand, SpawnCommand>();
        services.AddSingleton<ICommand, DespawnCommand>();
        services.AddSingleton<ICommand, AuraCommand>();
        services.AddSingleton<ICommand>(sp => new MaintenanceCommand(
            sp.GetRequiredService<IOptions<GameConfiguration>>().Value.WorldId,
            sp.GetRequiredService<IWorldMaintenanceRepository>(),
            sp.GetRequiredService<IWorldMaintenanceControl>(),
            sp.GetRequiredService<WorldMaintenanceCoordinator>()));
        services.AddSingleton<PvpToggle>();
        // Who is online, by id and name (#717): fed by PartyService from the world's online and offline hooks and
        // read by the party invite and the whisper, so the one instance must reach both.
        services.AddSingleton<OnlineCharacters>();
        services.AddSingleton<PartyService>();
        // Face-to-face trades (#1175): World, WorldServer and the dialogue's NPC window path hold the one instance.
        services.AddSingleton<TradeService>();
        // The characters whose Awakening meter has work (#1180): World attaches and detaches them, WorldServer's
        // Awakening stage takes them each tick, so both must hold the one instance.
        services.AddSingleton<AwakeningQueue>();
        // One chat budget per character, shared by plain chat, /p and /w (#722); World.LeaveWorldAsync forgets it.
        services.AddSingleton<ChatRateLimiter>();
        services.AddSingleton<ICommand, PvpCommand>();
        services.AddSingleton<ICommand, InviteCommand>();
        services.AddSingleton<ICommand, LeaveCommand>();
        services.AddSingleton<ICommand, KickCommand>();
        services.AddSingleton<ICommand, PromoteCommand>();
        services.AddSingleton<ICommand, PartyExperienceCommand>();
        services.AddSingleton<ICommand, PartyChatCommand>();
        services.AddSingleton<ICommand, WhisperCommand>();
        // The ignore list (#723).
        services.AddSingleton<ICommand, IgnoreCommand>();
        services.AddSingleton<ICommand, UnignoreCommand>();
        services.AddSingleton<ICommand, IgnoreListCommand>();
        services.AddSingleton<ICommandDispatcher, CommandDispatcher>();

        services.AddSingleton<IReferenceDataReloader, ReferenceDataReloader>();
        services.AddSingleton<ReloadRequestHandler>();
        services.AddSingleton<ScriptCatalogPublisher>();

        return services;
    }

    /// <summary>
    /// The script compiler and hot reloader. Hot reload compiles and loads every C# file put in its directory, so it is
    /// on in Development and off in every other environment unless <c>Scripts:HotReload:Enabled</c> says otherwise; off,
    /// the compiler creates and watches nothing (a world runs on a read-only root filesystem) and the reloader the world
    /// starts never reloads anything.
    /// </summary>
    public static IServiceCollection AddScriptHotReload(this IServiceCollection services)
    {
        services.AddOptions<ScriptHotReloadOptions>().BindConfiguration(ScriptHotReloadOptions.Section)
            .PostConfigure<IHostEnvironment>((options, environment) => options.Enabled ??= environment.IsDevelopment());
        services.AddSingleton<IScriptCompiler, ScriptCompiler>();
        services.AddSingleton<IScriptHotReloader, ScriptHotReloader>();
        return services;
    }

    /// <summary>World:Shutdown (#768): the restart drain's options, required and validated, and the host stop timeout.</summary>
    public static IServiceCollection AddWorldShutdown(this IServiceCollection services)
    {
        services
            .AddOptions<WorldShutdownConfiguration>()
            .BindConfiguration(WorldShutdownConfiguration.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // The world host only: the host gives every service's stop this long in all, and its 30 s default would
        // abandon a longer drain mid-countdown, and the close and the saves after it.
        services
            .AddOptions<HostOptions>()
            .Configure<IOptions<WorldShutdownConfiguration>>((host, shutdown) =>
                host.ShutdownTimeout = shutdown.Value.DrainTime + shutdown.Value.SaveMargin);
        return services;
    }
}
