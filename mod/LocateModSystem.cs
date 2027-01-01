using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Wildwood;

/// <summary>What the search can look for.</summary>
public enum LocateKind
{
    Monolith,
    Colossal,
    Stump,
    Den,
    Pond,
    MagicPond,
    Trunk,
    GiantTrunk,
}

/// <summary>The answer of a search.</summary>
/// <param name="Place">A free place beside the thing that was found, or null if there is none.</param>
/// <param name="Distance">Blocks to the thing. Without one: how far away the last checked place was.</param>
/// <param name="CheckedPlaces">How many possible places were looked at.</param>
/// <param name="Problem">Why the search stopped early, or null.</param>
/// <param name="Den">The kind of den that was found. Null for other things and for dens from before 0.8.1.</param>
/// <param name="Pond">What is special about the magical pond that was found. Null for other things.</param>
public sealed record LocateResult(
    BlockPos? Place, int Distance, int CheckedPlaces, string? Problem, DenKind? Den = null, PondFeatures? Pond = null);

/// <summary>
/// The command "/wildwood locate". The possible places follow from the world seed. But whether
/// something really stands there also depends on the ground. So this loads the possible places, the
/// nearest first, and looks at the blocks. Land that does not exist yet is generated for that.
/// </summary>
public class LocateModSystem : ModSystem
{
    // How many places are checked at most. Each one may need new land, which takes a few seconds.
    private const int MostMonoliths = 30;
    private const int MostColossals = 10;
    private const int MostStumps = 15;

    // Dens and ponds are common. So first look at the nearest places in land that exists already, and
    // only then at some places in new land. All of them lie at most this many chunks away.
    private const int MostExistingPlaces = 400;
    private const int MostNewPlaces = 30;
    private const int LongestDistanceInChunks = 100;

    // Possible places further away than this are not even listed.
    private const int LongestDistance = 40000;

    // The game loads land in the background. If it never answers, give up after this time.
    private const int LongestWaitInMilliseconds = 120_000;

    // A small monolith has 8 to 399 chiselled blocks, and a colossal one at least about 480.
    private const int FewestBlocksOfMonolith = 8;
    private const int FewestBlocksOfColossal = 400;

    /// <summary>A search that is going on.</summary>
    private sealed class Search
    {
        public required LocateKind Kind { get; init; }
        public required int FromX { get; init; }
        public required int FromZ { get; init; }
        public required Func<bool> IsStillWanted { get; init; }
        public required Action<LocateResult> OnFinished { get; init; }

        // Map regions for the two giant things, and chunks for all others.
        public required Queue<(int X, int Z)> Candidates { get; set; }

        public int CheckedPlaces { get; set; }
        public int LastDistance { get; set; }

        // Counts the requested chunks, to notice when one never comes.
        public int Requests { get; set; }
    }

    private ICoreServerAPI serverApi = null!;
    private WildwoodConfig config = null!;
    private Search? currentSearch;

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        config = WildwoodConfigFile.Get(api);
        CommandArgumentParsers parsers = api.ChatCommands.Parsers;
        api.ChatCommands.Create("wildwood")
            .WithDescription("Commands of the mod Wildwood")
            .RequiresPrivilege(Privilege.controlserver)
            .BeginSubCommand("locate")
            .WithDescription("Finds the nearest monolith, colossal monolith, giant stump, animal den, forest pond, magical pond or fallen hollow trunk. May generate new land.")
            .WithArgs(parsers.WordRange("kind", "monolith", "colossal", "stump", "den", "pond", "magicpond", "trunk", "gianttrunk"))
            .HandleWith(OnLocateCommand)
            .EndSubCommand();
    }

    // ------------------------------------------------------------------ The command

    private TextCommandResult OnLocateCommand(TextCommandCallingArgs args)
    {
        LocateKind kind = Enum.Parse<LocateKind>((string)args[0], ignoreCase: true);
        string name = GetName(kind);
        if (!IsEnabled(kind))
        {
            return TextCommandResult.Error($"The {name} is turned off in ModConfig/wildwood.json.");
        }

        // The console has no position, so it searches from the world spawn.
        EntityPos spawn = serverApi.World.DefaultSpawnPosition;
        Vec3d from = args.Caller.Pos ?? spawn.XYZ;
        IServerPlayer? player = args.Caller.Player as IServerPlayer;
        int chatGroup = args.Caller.FromChatGroupId;
        bool hasStarted = TryLocate(
            kind,
            (int)from.X,
            (int)from.Z,
            () => player == null || player.ConnectionState == EnumClientState.Playing,
            result => Answer(player, chatGroup, Describe(name, result, from, spawn)));
        return hasStarted
            ? TextCommandResult.Success($"Searching for the nearest {name}. This can take some minutes and may generate new land ...")
            : TextCommandResult.Error("Another search is still going on. Please wait for its answer.");
    }

    private static string GetName(LocateKind kind)
    {
        return kind switch
        {
            LocateKind.Colossal => "colossal monolith",
            LocateKind.Stump => "giant stump",
            LocateKind.Den => "animal den",
            LocateKind.Pond => "forest pond",
            LocateKind.MagicPond => "magical pond",
            LocateKind.Trunk => "hollow trunk",
            LocateKind.GiantTrunk => "giant hollow trunk",
            _ => "monolith",
        };
    }

    private bool IsEnabled(LocateKind kind)
    {
        return kind switch
        {
            LocateKind.Colossal or LocateKind.Stump or LocateKind.GiantTrunk => GetGiant(kind).IsEnabled(config),
            LocateKind.Den => config.AnimalDens,
            LocateKind.Pond => config.ForestPonds,
            LocateKind.MagicPond => config.MagicalPlaces,
            LocateKind.Trunk => config.HollowTrunks,
            _ => config.SmallMonoliths,
        };
    }

    private static string Describe(string name, LocateResult result, Vec3d from, EntityPos spawn)
    {
        if (result.Place == null)
        {
            string reason = result.Problem == null ? "" : $" The search stopped early: {result.Problem}.";
            return $"No {name} found. Checked {result.CheckedPlaces} possible places, up to {result.Distance} blocks away.{reason}";
        }

        // The game shows positions counted from the world spawn. "=" in the command means the real ones.
        BlockPos place = result.Place;
        int shownX = place.X - (int)spawn.X;
        int shownZ = place.Z - (int)spawn.Z;
        string direction = GetDirection(place.X - from.X, place.Z - from.Z);
        string foundName = result.Den?.Name ?? result.Pond?.GetName() ?? name;
        string article = foundName[0] == 'a' ? "an" : "a";
        return $"Found {article} {foundName},{result.Distance} blocks to the {direction}, at {shownX}, {place.Y}, {shownZ}."
            + $" To go there: /tp ={place.X} {place.Y} ={place.Z}";
    }

    /// <summary>The direction in words. In the game, north is towards smaller z.</summary>
    private static string GetDirection(double x, double z)
    {
        string[] names = { "east", "southeast", "south", "southwest", "west", "northwest", "north", "northeast" };
        int eighth = (int)Math.Round(Math.Atan2(z, x) / (Math.PI / 4));
        return names[(eighth + names.Length) % names.Length];
    }

    private void Answer(IServerPlayer? player, int chatGroup, string text)
    {
        if (player == null)
        {
            Mod.Logger.Notification(text);
        }
        else if (player.ConnectionState == EnumClientState.Playing)
        {
            player.SendMessage(chatGroup, text, EnumChatType.CommandSuccess);
        }
    }

    // ------------------------------------------------------------------ The search

    /// <summary>Starts a search. It goes on in the background, and never blocks the server.</summary>
    /// <param name="isStillWanted">Is asked before each new place. False stops the search.</param>
    /// <param name="onFinished">Gets the answer, on the main thread of the server.</param>
    /// <returns>False if another search is still going on.</returns>
    public bool TryLocate(LocateKind kind, int fromX, int fromZ, Func<bool> isStillWanted, Action<LocateResult> onFinished)
    {
        if (currentSearch != null)
        {
            return false;
        }

        currentSearch = new Search
        {
            Kind = kind,
            FromX = fromX,
            FromZ = fromZ,
            IsStillWanted = isStillWanted,
            OnFinished = onFinished,
            Candidates = new Queue<(int X, int Z)>(FindCandidates(kind, fromX, fromZ)),
        };

        // Start a moment later, so that the command can first say that it is searching.
        Search search = currentSearch;
        bool isCommon = IsCommon(kind);
        serverApi.Event.EnqueueMainThreadTask(() => RunStep(search, () =>
        {
            if (isCommon)
            {
                PutExistingLandFirst(search);
            }
            else
            {
                CheckNext(search);
            }
        }), "wildwood-locate");
        return true;
    }

    /// <summary>Asks which of the places exist already, sorts those to the front, and then goes on.</summary>
    private void PutExistingLandFirst(Search search)
    {
        (int X, int Z)[] places = search.Candidates.ToArray();
        if (places.Length == 0)
        {
            CheckNext(search);
            return;
        }

        bool[] exists = new bool[places.Length];
        int openAnswers = places.Length;
        int request = ++search.Requests;
        for (int index = 0; index < places.Length; index++)
        {
            int place = index;

            // The answers can come from another thread, so collect them on the main one.
            serverApi.WorldManager.TestMapChunkExists(places[place].X, places[place].Z, doesExist => serverApi.Event.EnqueueMainThreadTask(() =>
            {
                exists[place] = doesExist;
                openAnswers--;
                if (openAnswers == 0 && currentSearch == search && search.Requests == request)
                {
                    IEnumerable<(int X, int Z)> oldLand = places.Where((_, number) => exists[number]);
                    IEnumerable<(int X, int Z)> newLand = places.Where((_, number) => !exists[number]).Take(MostNewPlaces);
                    search.Candidates = new Queue<(int X, int Z)>(oldLand.Concat(newLand));
                    RunStep(search, () => CheckNext(search));
                }
            }, "wildwood-locate"));
        }

        GiveUpLater(search, request);
    }

    /// <summary>Ends the search if there is no answer to this request after some time.</summary>
    private void GiveUpLater(Search search, int request)
    {
        serverApi.Event.RegisterCallback(
            _ =>
            {
                if (currentSearch == search && search.Requests == request)
                {
                    Finish(search, null, search.LastDistance, "the land took too long to load");
                }
            },
            LongestWaitInMilliseconds);
    }

    /// <summary>Lists the possible places inside of the world, the nearest first.</summary>
    private IEnumerable<(int X, int Z)> FindCandidates(LocateKind kind, int x, int z)
    {
        const int chunkSize = ForestWorld.ChunkSize;
        long worldSeed = serverApi.WorldManager.Seed;
        if (kind == LocateKind.Monolith)
        {
            return MonolithSites.FindNear(worldSeed, x, z, LongestDistance)
                .Select(place => (place.X / chunkSize, place.Z / chunkSize))
                .Where(chunk => IsInsideWorld(chunk.Item1, chunk.Item2))
                .Take(MostMonoliths);
        }

        if (IsCommon(kind))
        {
            const int side = 2 * LongestDistanceInChunks + 1;
            return Enumerable.Range(0, side * side)
                .Select(number => (X: number % side - LongestDistanceInChunks, Z: number / side - LongestDistanceInChunks))
                .OrderBy(offset => offset.X * offset.X + offset.Z * offset.Z)
                .Select(offset => (X: x / chunkSize + offset.X, Z: z / chunkSize + offset.Z))
                .Where(chunk => IsInsideWorld(chunk.X, chunk.Z) && kind switch
                {
                    LocateKind.Den => DenModSystem.FindKind(worldSeed, chunk.X, chunk.Z) >= 0,
                    LocateKind.Pond => PondModSystem.IsCandidate(worldSeed, chunk.X, chunk.Z),
                    LocateKind.MagicPond => MagicalPondSites.IsCandidate(worldSeed, chunk.X, chunk.Z),
                    _ => HollowTrunkSites.IsMediumCandidate(worldSeed, chunk.X, chunk.Z),
                })
                .Take(MostExistingPlaces);
        }

        // shortcut: these are sorted by the middle of their region. The real place can be up to 300
        // blocks beside it, so of two nearly equally near ones, the further one may win.
        GiantKind giant = GetGiant(kind);
        return giant.FindRegionsNear(worldSeed, x, z, LongestDistance, config.FrequentColossalMonolithsForTesting, giant.GetShare(config))
            .Where(region => IsInsideWorld(GetMiddleChunk(region.RegionX), GetMiddleChunk(region.RegionZ)))
            .Take(kind == LocateKind.Colossal ? MostColossals : MostStumps);
    }

    /// <summary>True for the kinds that have a possible place every few hundred blocks, and a note in its chunk.</summary>
    private static bool IsCommon(LocateKind kind)
    {
        return kind is LocateKind.Den or LocateKind.Pond or LocateKind.MagicPond or LocateKind.Trunk;
    }

    private static GiantKind GetGiant(LocateKind kind)
    {
        return kind switch
        {
            LocateKind.Stump => GiantKind.Stump,
            LocateKind.GiantTrunk => GiantKind.HollowTrunk,
            _ => GiantKind.ColossalMonolith,
        };
    }

    private static int GetMiddleChunk(int region)
    {
        return region * ColossalSites.RegionSize + ColossalSites.RegionSize / 2;
    }

    private bool IsInsideWorld(int chunkX, int chunkZ)
    {
        return chunkX >= 0
            && chunkZ >= 0
            && chunkX < serverApi.WorldManager.MapSizeX / ForestWorld.ChunkSize
            && chunkZ < serverApi.WorldManager.MapSizeZ / ForestWorld.ChunkSize;
    }

    private void CheckNext(Search search)
    {
        if (!search.IsStillWanted())
        {
            Finish(search, null, search.LastDistance, "nobody waits for the answer any more");
            return;
        }

        if (!search.Candidates.TryDequeue(out (int X, int Z) candidate))
        {
            Finish(search, null, search.LastDistance, null);
            return;
        }

        if (search.Kind is not (LocateKind.Colossal or LocateKind.Stump or LocateKind.GiantTrunk))
        {
            CheckChunk(search, candidate.X, candidate.Z);
            return;
        }

        // The forest map of a region only exists after one of its chunks was loaded. This map
        // tells which chunk of the region is the possible place.
        int middleX = GetMiddleChunk(candidate.X);
        int middleZ = GetMiddleChunk(candidate.Z);
        LoadChunk(search, middleX, middleZ, () =>
        {
            IMapChunk? mapChunk = serverApi.WorldManager.GetMapChunk(middleX, middleZ);
            GiantSiteModSystem sites = serverApi.ModLoader.GetModSystem<GiantSiteModSystem>();
            (int ChunkX, int ChunkZ)? place = mapChunk == null
                ? null
                : sites.FindCandidate(GetGiant(search.Kind), mapChunk, candidate.X, candidate.Z);
            if (place == null)
            {
                NoteCheckedPlace(search, middleX, middleZ);
                CheckNext(search);
                return;
            }

            CheckChunk(search, place.Value.ChunkX, place.Value.ChunkZ);
        });
    }

    private void CheckChunk(Search search, int chunkX, int chunkZ)
    {
        LoadChunk(search, chunkX, chunkZ, () =>
        {
            NoteCheckedPlace(search, chunkX, chunkZ);
            DenKind? den = null;
            BlockPos? place = search.Kind switch
            {
                LocateKind.Den => FindDen(chunkX, chunkZ, out den),
                LocateKind.Pond => FindPond(chunkX, chunkZ, PondModSystem.NoteKey),
                LocateKind.MagicPond => FindPond(chunkX, chunkZ, PondModSystem.MagicalNoteKey),
                LocateKind.Trunk => FindTrunk(chunkX, chunkZ, isGiantWanted: false),
                LocateKind.GiantTrunk => FindTrunk(chunkX, chunkZ, isGiantWanted: true),
                _ => FindInChunk(search.Kind, chunkX, chunkZ),
            };
            if (place == null)
            {
                CheckNext(search);
                return;
            }

            PondFeatures? pond = search.Kind == LocateKind.MagicPond
                ? PondFeatures.FromNote(serverApi.WorldManager.GetMapChunk(chunkX, chunkZ)?.GetModdata<int[]>(PondModSystem.FeaturesNoteKey))
                : null;
            Finish(search, place, GetDistance(search, place.X, place.Z), null, den, pond);
        });
    }

    private void NoteCheckedPlace(Search search, int chunkX, int chunkZ)
    {
        const int half = ForestWorld.ChunkSize / 2;
        search.CheckedPlaces++;
        int distance = GetDistance(search, chunkX * ForestWorld.ChunkSize + half, chunkZ * ForestWorld.ChunkSize + half);
        search.LastDistance = Math.Max(search.LastDistance, distance);
    }

    private static int GetDistance(Search search, int x, int z)
    {
        double differenceX = x - search.FromX;
        double differenceZ = z - search.FromZ;
        return (int)Math.Sqrt(differenceX * differenceX + differenceZ * differenceZ);
    }

    /// <summary>Loads or generates one chunk column in the background, and then goes on.</summary>
    private void LoadChunk(Search search, int chunkX, int chunkZ, Action onLoaded)
    {
        int request = ++search.Requests;
        ChunkLoadOptions options = new ChunkLoadOptions
        {
            OnLoaded = () =>
            {
                // Ignore an answer that comes after the search gave up.
                if (currentSearch == search && search.Requests == request)
                {
                    RunStep(search, onLoaded);
                }
            },
        };
        serverApi.WorldManager.LoadChunkColumnPriority(chunkX, chunkZ, options);
        GiveUpLater(search, request);
    }

    /// <summary>An error must not leave the search open, or no other one could ever start.</summary>
    private void RunStep(Search search, Action step)
    {
        try
        {
            step();
        }
        catch (Exception error)
        {
            Mod.Logger.Error("The search for a {0} failed.", GetName(search.Kind));
            Mod.Logger.Error(error);
            if (currentSearch == search)
            {
                Finish(search, null, search.LastDistance, "an error, see server-main.log");
            }
        }
    }

    private void Finish(Search search, BlockPos? place, int distance, string? problem, DenKind? den = null, PondFeatures? pond = null)
    {
        currentSearch = null;
        search.OnFinished(new LocateResult(place, distance, search.CheckedPlaces, problem, den, pond));
    }

    // ------------------------------------------------------------------ Reading the notes

    /// <summary>A place on the ground before the opening of the den of this chunk, or null without a den.</summary>
    private BlockPos? FindDen(int chunkX, int chunkZ, out DenKind? kind)
    {
        kind = null;
        if (serverApi.WorldManager.GetMapChunk(chunkX, chunkZ)?.GetModdata<int[]>(DenModSystem.NoteKey) is not { Length: >= 4 } note)
        {
            return null;
        }

        kind = note.Length > 4 ? DenKind.All[note[4]] : null;
        double angle = note[3] * Math.PI / 8;
        double distance = (kind ?? DenKind.Wolf).Reach;
        return GetPlaceOnGround(note[0] + (int)Math.Round(distance * Math.Cos(angle)), note[2] + (int)Math.Round(distance * Math.Sin(angle)));
    }

    /// <summary>A place on the bank of the pond of this chunk, or null without a pond of Wildwood.</summary>
    private BlockPos? FindPond(int chunkX, int chunkZ, string noteKey)
    {
        int[]? note = serverApi.WorldManager.GetMapChunk(chunkX, chunkZ)?.GetModdata<int[]>(noteKey);
        return note == null ? null : GetPlaceOnGround(note[0] + PondShape.Reach, note[2]);
    }

    /// <summary>A place in front of the hollow trunk of this chunk, or null without one.</summary>
    private BlockPos? FindTrunk(int chunkX, int chunkZ, bool isGiantWanted)
    {
        HollowTrunkNote? note = HollowTrunkNote.Find(serverApi.WorldManager.GetMapChunk(chunkX, chunkZ));
        if (note == null || (isGiantWanted && note.Size != TrunkSize.Giant))
        {
            return null;
        }

        // The end of a giant trunk can lie in the neighbour chunk, which may not be loaded. Then the note has
        // no ground for it, so take the nearest place in this chunk.
        (int x, int z) = HollowTrunkModSystem.GetPlaceInFront(note);
        int startX = chunkX * ForestWorld.ChunkSize;
        int startZ = chunkZ * ForestWorld.ChunkSize;
        return GetPlaceOnGround(
            Math.Clamp(x, startX, startX + ForestWorld.ChunkSize - 1),
            Math.Clamp(z, startZ, startZ + ForestWorld.ChunkSize - 1));
    }

    private BlockPos GetPlaceOnGround(int x, int z)
    {
        // Not the height for the rain, or the place would be on top of a tree.
        BlockPos place = new BlockPos(x, 0, z, 0);
        place.Y = serverApi.World.BlockAccessor.GetTerrainMapheightAt(place) + 1;
        return place;
    }

    // ------------------------------------------------------------------ Looking at the blocks

    /// <summary>
    /// Looks for the chiselled blocks of the thing in a loaded chunk. This also works for land from
    /// older versions, and it sees when players have taken the thing away.
    /// </summary>
    /// <returns>A free place beside it, or null if it is not there.</returns>
    private BlockPos? FindInChunk(LocateKind kind, int chunkX, int chunkZ)
    {
        List<Cuboidi> buildings = FindBuildings(chunkX, chunkZ);
        List<BlockPos> stoneBlocks = new List<BlockPos>();
        List<BlockPos> stumpBlocks = new List<BlockPos>();
        IBlockAccessor blockAccessor = serverApi.World.BlockAccessor;
        for (int chunkY = 0; chunkY < serverApi.WorldManager.MapSizeY / ForestWorld.ChunkSize; chunkY++)
        {
            IServerChunk? chunk = serverApi.WorldManager.GetChunk(chunkX, chunkY, chunkZ);
            if (chunk == null)
            {
                continue;
            }

            foreach ((BlockPos position, BlockEntity blockEntity) in chunk.BlockEntities)
            {
                if (blockEntity is not BlockEntityMicroBlock { BlockIds.Length: > 0 } chiselled)
                {
                    continue;
                }

                if (TreeRoot.IsGiantStump(blockAccessor, position))
                {
                    stumpBlocks.Add(position);
                }
                else if (IsStone(chiselled) && !buildings.Exists(area => area.Contains(position)))
                {
                    stoneBlocks.Add(position);
                }
            }
        }

        bool isColossal = stoneBlocks.Count >= FewestBlocksOfColossal;
        bool isThere = kind switch
        {
            LocateKind.Stump => stumpBlocks.Count > 0,
            LocateKind.Colossal => isColossal,
            _ => stoneBlocks.Count >= FewestBlocksOfMonolith && !isColossal,
        };
        return isThere ? FindPlaceBeside(kind, kind == LocateKind.Stump ? stumpBlocks : stoneBlocks, chunkX, chunkZ) : null;
    }

    private bool IsStone(BlockEntityMicroBlock chiselled)
    {
        return chiselled.BlockName != ShapeLook.BoulderName && Array.Exists(
            chiselled.BlockIds,
            id => serverApi.World.GetBlock(id)?.BlockMaterial == EnumBlockMaterial.Stone);
    }

    /// <summary>Ruins of the game contain chiselled stone too, so their area does not count.</summary>
    private List<Cuboidi> FindBuildings(int chunkX, int chunkZ)
    {
        BlockPos from = new BlockPos(chunkX * ForestWorld.ChunkSize, 0, chunkZ * ForestWorld.ChunkSize, 0);
        BlockPos to = from.AddCopy(ForestWorld.ChunkSize - 1, serverApi.WorldManager.MapSizeY, ForestWorld.ChunkSize - 1);
        List<Cuboidi> buildings = new List<Cuboidi>();
        serverApi.World.BlockAccessor.WalkStructures(from, to, structure =>
        {
            if (ForestWorld.IsBuilding(structure))
            {
                buildings.Add(structure.Location);
            }
        });
        return buildings;
    }

    /// <summary>
    /// The crack of a stump is not saved. It is where the wall has the fewest blocks in the way of a
    /// player. All of the stump lies in its own chunk.
    /// </summary>
    private BlockPos FindPlaceAtCrack(GiantNote stump)
    {
        const int directions = 48;
        IBlockAccessor blockAccessor = serverApi.World.BlockAccessor;
        double crackAngle = 0;
        int fewestBlocks = int.MaxValue;
        for (int direction = 0; direction < directions; direction++)
        {
            double angle = direction * 2 * Math.PI / directions;
            int blocks = 0;
            for (int distance = 4; distance <= GiantStump.TrunkRadius + 1; distance++)
            {
                int wallX = stump.X + (int)Math.Round(Math.Cos(angle) * distance);
                int wallZ = stump.Z + (int)Math.Round(Math.Sin(angle) * distance);
                for (int up = 1; up <= 2; up++)
                {
                    Block block = blockAccessor.GetBlock(new BlockPos(wallX, stump.Ground + up, wallZ, 0));
                    blocks += block.BlockMaterial == EnumBlockMaterial.Wood || block.EntityClass != null ? 1 : 0;
                }
            }

            if (blocks < fewestBlocks)
            {
                fewestBlocks = blocks;
                crackAngle = angle;
            }
        }

        int x = stump.X + (int)Math.Round(Math.Cos(crackAngle) * GiantStump.Reach);
        int z = stump.Z + (int)Math.Round(Math.Sin(crackAngle) * GiantStump.Reach);
        return new BlockPos(x, blockAccessor.GetRainMapHeightAt(x, z) + 1, z, 0);
    }

    private BlockPos FindPlaceBeside(LocateKind kind, List<BlockPos> blocks, int chunkX, int chunkZ)
    {
        GiantNote? stump = kind == LocateKind.Stump ? GiantNote.Find(serverApi, GiantKind.Stump, chunkX, chunkZ) : null;
        if (stump != null)
        {
            return FindPlaceAtCrack(stump);
        }

        // The neighbour chunk may not be loaded, so stay in this one.
        int distanceBeside = kind == LocateKind.Monolith ? Monolith.Reach + 2 : ColossalMonolith.Reach + 1;
        int middleX = (int)blocks.Average(position => position.X);
        int middleZ = (int)blocks.Average(position => position.Z);
        int x = Math.Min(middleX + distanceBeside, chunkX * ForestWorld.ChunkSize + ForestWorld.ChunkSize - 1);
        int ground = serverApi.World.BlockAccessor.GetRainMapHeightAt(x, middleZ);
        return new BlockPos(x, ground + 1, middleZ, 0);
    }
}
