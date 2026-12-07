namespace OverSmithed.Core
{
    /// <summary>
    /// Every sound effect of the game (FLOW-11). The clips and settings of each one are in the
    /// <see cref="SoundLibrary"/> asset. The numbers are saved in the asset: never change them, only add new ones.
    /// </summary>
    public enum Sfx
    {
        None = 0,

        // Menus (UI)
        UiMove = 1,
        UiClick = 2,
        UiBack = 3,
        UiError = 4,
        UiOpen = 5,
        UiShutter = 6,
        UiShutterLift = 7,

        // Lobby and world map
        LobbyJoin = 20,
        LobbyLeave = 21,
        LobbySkin = 22,
        MapNode = 23, // not used any more: no sound on the level spots
        MapStart = 24,

        // Players
        PlayerPickup = 40,
        PlayerThrow = 41,
        PlayerDash = 42,
        PlayerFall = 43,
        PlayerRespawn = 44,

        // An item put down or landing, by what it is made of (see ItemDefinition.SoundMaterial)
        ItemMetal = 60,
        ItemWood = 61,
        ItemSoft = 62,
        ItemStone = 63,
        ItemPlate = 64,
        ItemGlass = 65,

        // Counters, crates, trays
        CrateTake = 80,
        Trash = 81,
        TrayReturn = 82,
        TrayComplete = 83,
        CrateRefused = 84,

        // Stations
        AnvilStrike = 100,
        SawStroke = 101,
        SewSnip = 102,
        GrindstoneLoop = 103,
        FurnaceLoop = 104,
        FurnaceWarningLoop = 105,
        FireLoop = 106,
        FireStart = 107,
        ItemBurnt = 108,
        SteamHiss = 109,
        StationDone = 110,
        StationChoice = 111,
        FurnaceAlarm = 112,

        // Orders and the shift
        OrderNew = 130,
        OrderDelivered = 131,
        OrderLost = 132,
        ShiftCount = 133,
        ShiftGo = 134,
        ShiftTick = 135,
        ShiftEnd = 136,
        ResultsStar = 137,
        ResultsCoin = 138,
        ResultsThreeStars = 139,
    }
}
