import { coinName } from "./coinNames.js";
import { serverNumber } from "./websiteServerName.js";
import { formatWorldRateRange, resolveWorldCardRates } from "./websiteWorldRates.js";
import { getHostTimeZone, setHostTimeZone } from "./hostTimeZone.js";
import { websiteEventTime } from "./websiteEventTime.js";
import { loadWebsiteSettings } from "./websiteTheme.js";
void loadWebsiteSettings();
import { applyBrandPackToDocument, loadVerifiedBrandPack } from "./ui/hostMediaLoader.js";
if (typeof document !== "undefined") {
  void loadVerifiedBrandPack().then((pack) => applyBrandPackToDocument(pack));
}
import { mountBonusText, mountTierName, mountTooltip } from "./mountChainText.js";
import { loadGameName, showCommunityLinks } from "./gameName.js";
import { appendSeasonToUrl, parseLaunchSeason } from "./launchSeason.js";
import { isPartShown, showPart } from "./websiteParts.js";
import { resolveWebsiteCopy, shouldHideMasterForSeason } from "./websiteSeasonCopy.js";
import { movingDataText, parseMovingData } from "./net/realmDiscovery.js";
import { renderVietQrSvgDataUrl } from "./vietqr.js";

type Language = "en" | "vi";
const copy = {
  en: {
    missionsNav: "Missions",
    missionsTitle: "Today's missions",
    missionsHint: "Finish them in the game and claim the rewards in the missions window (J). Daily missions start again every day, weekly ones on Monday.",
    missionsDaily: "Daily",
    missionsWeekly: "Weekly",
    missionsReset: "New daily missions in",
    missionsOffline: "The missions are unavailable: the server didn't answer.",
    missionsNone: "No missions right now.",
    missionsReward: "Reward",
    missionsStreak: "Finish the daily missions several days in a row: every %d days pays a bonus (%s).",
    missionsCap: "Earned coins (online time, level milestones, invites, login calendar): at most %d a day per account.",
    newNav: "New players",
    newTitle: "Your first half hour",
    newHint: "New characters get a starter kit at their first login and a guide in the game (Y): every step pays a reward, and finishing them all pays a final one. You can skip it at any time.",
    newKit: "Starter kit",
    newKitPerAccount: "Once per account, for its first new character.",
    newKitPerCharacter: "For every new character.",
    newKitMoneyPerAccount: "%s: once per account, for its first new character.",
    newKitAll: "Every class",
    newKitPoints: "%d extra stat points",
    newKitBuff: "%s for %d minutes",
    newKitBuffPlain: "An EXP buff for %d minutes",
    newSkill: "skill",
    newLuck: "luck",
    newStack: "stacks of %d",
    newSteps: "Guide steps",
    newOptional: "optional",
    newFinal: "When every step is done",
    newOffline: "The new-player guide is unavailable: the server didn't answer.",
    newOff: "The new-player guide and starter kit are switched off on this server.",
    newLevel: "Characters up to level %d count as new too.",
    newGiftsPerAccount: "Each account gets the gifts of the guide once.",
    bossesNav: "World bosses",
    bossesTitle: "World bosses",
    bossesHint: "Strong bosses appear on a schedule (Sydney time; your own time in brackets). Everyone who deals damage shares the rewards by rank: the top 3, the top 10, everyone with enough damage, and the last hit. No damage, no reward. Kills give boss-hunt points for the weekly ranking.",
    bossesOffline: "The world bosses are unavailable: the server didn't answer.",
    bossesNone: "No world bosses right now.",
    bossesOff: "World bosses are switched off on this server.",
    bossesNext: "Next spawn",
    bossesIn: "in",
    bossesYourTime: "Your time",
    bossesAt: "At",
    bossesAlive: "On the map now — leaves in",
    bossesMap: "Map",
    bossesTimes: "Every day at",
    bossesEvery: "Every %d hours from",
    bossesDays: "On",
    bossesRewardTop1: "Rank 1",
    bossesRewardTop2: "Rank 2",
    bossesRewardTop3: "Rank 3",
    bossesRewardTop10: "Ranks 4–10",
    bossesRewardParticipation: "Everyone with at least %s% of the damage",
    bossesRewardLastHit: "Last hit",
    bossesLastKill: "Last kill",
    bossesLeft: "left without being killed",
    bossesLastHit: "last hit",
    bossesNews: "Announcements",
    bossesWeek: "This week's rankings",
    bossesWeekEnds: "The week ends in",
    bossesLastWeek: "Last week's winners",
    guildsNav: "Guilds",
    guildsTitle: "Guild levels and the weekly ladder",
    guildsHint: "Members raise their guild's level by playing: monsters, events, world bosses, missions, time in the game and the castle siege. Each level gives the online members a small buff. Every Monday at 00:00 (Sydney time) the top guilds of the week get rewards for every member.",
    guildsOffline: "The guilds are unavailable: the server didn't answer.",
    guildsOff: "Guild levels are switched off on this server.",
    guildsLadder: "This week's ladder",
    guildsLastWeek: "Last week's winners",
    guildsWeekOf: "Week of",
    guildsAll: "Guilds by level",
    guildsSieges: "Castle siege results",
    guildsNoSieges: "No castle siege was won yet.",
    guildsLevels: "Levels and buffs",
    guildsGuild: "Guild",
    guildsLevel: "Level",
    guildsPoints: "Points",
    guildsXp: "Guild XP",
    guildsMembers: "Members",
    guildsCoins: "Coins each",
    guildsBuff: "Buff",
    guildsNone: "No guild has points yet.",
    guildsNoBuff: "none",
    guildsExp: "EXP",
    guildsZen: "zen from monsters",
    guildsDefense: "defense",
    guildsRewards: "Monday rewards for every member",
    guildsMaster: "the guild master gets %d more",
    guildsSources: "Guild XP",
    guildsCap: "up to %d a day per member",
    guildsWeekEnds: "The week ends in",
    guildsSourceMonsterKill: "a monster",
    guildsSourceEventFinish: "an event finished",
    guildsSourceEventWin: "an event won",
    guildsSourceWorldBossKill: "a world boss kill",
    guildsSourceWorldBossDamage: "per % of a world boss's damage",
    guildsSourceMission: "a mission",
    guildsSourceOnlineTime: "per %d minutes in the game",
    guildsSourceCastleSiege: "the castle siege won",
    communityNav: "Community",
    communityTitle: "Join the community",
    communityHint: "Chat with other players, hear about events first and get free coins: once for linking your account to our Discord, once for joining our Zalo group. Community events give rewards for a code word or to the winners.",
    communityJoin: "Join us:",
    communityCoins: "How to get the coins",
    communityEvents: "Community events",
    communityHighlights: "Recent highlights",
  communitySeeAll: "See all",
    communityNoEvents: "No community events right now.",
    communityNoHighlights: "Nothing to show yet: rare drops, world boss kills and guild news appear here.",
    communityOffline: "The community section is unavailable: the server didn't answer.",
    communityOff: "Community rewards are switched off on this server.",
    communityDiscordHow: "Discord: join our server, open the community window (K) in the game, get a link code and type /link CODE in Discord. You get %s once.",
    communityZaloHow: "Zalo: join our group, claim in the community window (K) and post the code you get in the group. The admin approves it and you get %s once.",
    communityCodeHow: "Enter the event's code in the community window (K), once per account.",
    communityWinnersHow: "Winners",
    communityReward: "Reward",
    communityOpen: "Running",
    communityUpcoming: "Starts",
    communityEnded: "Over",
    communityUntil: "until",
    racesNav: "Top races",
    racesTitle: "Top races",
    racesHint: "Race the other players by day, week or month: resets, levels, boss hunting, events and more, some per class. The best ranks win coins and items, paid once when a race ends. In the game: the top races window (Shift+D).",
    racesRunning: "Running now",
    racesNone: "No top race is running right now.",
    racesUpcoming: "Coming races",
    racesHistory: "Past winners",
    racesNoHistory: "No race has finished yet.",
    racesOffline: "The top races are unavailable: the server didn't answer.",
    racesOff: "Top races are switched off on this server.",
    racesEnds: "Ends in %s",
    racesEndsAt: "%s Sydney time (%s your time)",
    racesStarts: "Starts %s Sydney time (%s your time)",
    racesPrizes: "Prizes",
    racesMinimum: "At least %s for a prize.",
    racesNobody: "Nobody yet.",
    racesNobodyTook: "nobody took part",
    racesRank: "Rank %d",
    racesRanks: "Ranks %d-%d",
    racesPlayer: "Player",
    racesValue: "Value",
    racesAll: "all classes",
    racesOnly: "only %s",
    racesPerClass: "a table per class",
    racesGuilds: "guilds (every member gets the prize)",
    racesDaily: "daily",
    racesWeekly: "weekly",
    racesMonthly: "monthly",
    racesCustom: "special dates",
    racesKindResetsGained: "Resets done",
    racesKindLevelsGained: "Levels gained",
    racesKindLevelReached: "Highest level reached",
    racesKindBossHuntPoints: "Boss-hunt points",
    racesKindPkKills: "Players defeated (PK)",
    racesKindEventWins: "Event wins",
    racesKindGuildPoints: "Guild points",
    racesKindMonsterKills: "Monsters defeated",
    racesKindOnlineMinutes: "Minutes in the game",
    racesClass0: "Dark Wizard",
    racesClass1: "Dark Knight",
    racesClass2: "Fairy Elf",
    racesClass3: "Magic Gladiator",
    racesClass4: "Dark Lord",
    racesClass5: "Summoner",
    racesClass6: "Rage Fighter",
    giftNav: "Gift codes",
    giftTitle: "Gift codes",
    giftHint: "Gift codes give coins, zen and items. Enter one in the game with /code CODE in the chat or in the gift code window (community window K, or the touch \"more\" menu), or on the account page with your account name and password. Each code has its own rules: dates (Sydney time), uses, once per account or per character, levels or classes.",
    giftAccountLink: "Enter a code on the account page",
    giftNone: "No public gift code right now: watch the community posts.",
    giftOffline: "The gift codes are unavailable: the server didn't answer.",
    giftOff: "Gift codes are switched off on this server.",
    giftUntil: "until %s Sydney time (%s your time)",
    giftFrom: "from %s Sydney time (%s your time)",
    giftLeft: "%s uses left",
    giftPerAccount: "once per account",
    giftPerCharacter: "once per character",
    giftLevels: "level %s",
    giftNoWebsite: "On this server, codes are entered in the game only.",
    resetsNav: "Resets",
    resetsTitle: "Reset ranking and relife",
    resetsHint: "Resets done this month (Sydney time) and the relifes (grand resets). Reset with the reset NPC or /reset, see what the next one needs with /reset info, do a relife with /relife, or let the server reset your character while it's offline leveling with /autoreset on. You can also reset, add or clear stat points and switch the delegated reset on the account page.",
    resetsAccountLink: "Reset on the account page",
    resetsMonth: "This month (%s)",
    resetsPrevious: "Last month (%s)",
    resetsRelifes: "Relifes",
    resetsRules: "Reset tiers",
    resetsNone: "No resets yet.",
    resetsNoRelifes: "No relifes yet.",
    resetsOffline: "The reset ranking is unavailable: the server didn't answer.",
    resetsOff: "The reset system is switched off on this server.",
    resetsCount: "Resets",
    resetsRelifeCount: "Relife",
    resetsTierRange: "Resets %s",
    resetsTierLine: "level %s · %s · %s points (%s) · %s a day",
    resetsModeTotal: "total",
    resetsModeAdd: "added",
    resetsModeKeep: "kept",
    resetsNoLimit: "no limit",
    resetsFree: "free",
    resetsVipLine: "VIP: %s levels lower, %s% off zen, %s% off coins, %s more resets a day.",
    resetsRelifeLine: "Relife after %s resets at level %s: %s; keeps %s% of the resets, +%s permanent points per relife, at most %s.",
    bossesNoEntries: "No entries yet.",
    bossesRankBossHunt: "Boss hunt",
    bossesRankBloodCastle: "Blood Castle",
    bossesRankDevilSquare: "Devil Square",
    bossesRankChaosCastle: "Chaos Castle",
    bossesCastleSiege: "Castle siege winners",
    bossesCastleSiegeText: "Every member of the guild that wins the castle siege gets %d coins at the end of the week.",
    bossesPrizes: "Weekly prizes (top 10)",
    bossesRank: "Rank",
    bossesName: "Character",
    bossesDamage: "Damage",
    bossesPoints: "Points",
    bossesCoins: "Coins",
    calculatorNav: "Calculator",
    buildPlannerNav: "Build Planner",
    phoneNav: "Phone",
    phoneTitle: "Play on your phone",
    phoneIntro: "The game runs in the phone's browser and installs to the home screen like an app; nothing to download.",
    phoneOpen: "Open the game",
    phoneOpenText: "On the phone, open this site's address in Chrome (Android) or Safari (iPhone) and tap Play.",
    phoneInstall: "Add it to the home screen",
    phoneInstallText: "Android, Chrome: menu ⋮, then \"Add to Home screen\" or \"Install app\". iPhone, Safari: the share button, then \"Add to Home Screen\". It then opens full screen from its icon.",
    phoneControls: "Play sideways",
    phoneControlsText: "Turn the phone sideways. Tap to walk, the ⚔ button fights the nearest monster, the 1–5 and Q W E R buttons use skills and potions, ⋯ opens the other windows (guild, friends, quests, missions, cash shop) and ⛶ goes full screen.",
    scheduleNav: "Schedule",
    levels: "levels",
    levelRange: "Character level",
    minutes: "Minutes",
    feeShort: "Fee",
    eventPlayers: "Players",
    showAll: "Show all",
    showMore: "See more",
    showLess: "Show fewer",
    scheduleTitle: "Starting in the next 24 hours.",
    ttAll: "All",
    ttEvents: "Events",
    ttInvasions: "Invasions",
    ttBosses: "Bosses",
    ttColName: "Event / Boss",
    ttColSydney: "Next (Sydney)",
    ttColLocal: "Your time",
    ttColCountdown: "Status",
    ttColMap: "Map",
    ttColDrops: "Drops",
    ttColSchedule: "Daily (Sydney)",
    ttActive: "Active now",
    ttNone: "No scheduled entries in this category.",
    ttOffline: "Full timetable is unavailable while this server is offline or the feature is disabled.",
    ttGmWinners: "Recent Find the GM winners",
    luckyNav: "Lucky number",
    luckyTitle: "Daily lucky number.",
    luckyOffline: "Daily lucky number is currently turned off or unavailable.",
    luckyDate: "Date",
    luckyWinning: "Winning #",
    luckyWinners: "Winners",
    luckyNone: "No draws recorded yet.",
    luckyExact: "exact",
    luckyFee: "Fee",
    luckyFree: "Free",
    marriageNav: "Marriage",
    marriageTitle: "Married couples in the realm.",
    marriageOffline: "Marriage is currently turned off or unavailable.",
    marriagePair: "Couple",
    marriageCoupleTitle: "Title",
    marriageDate: "Married (Sydney)",
    marriageDays: "Days",
    marriageNone: "No married couples yet.",
    rankingsNav: "Rankings",
    itemHistoryNav: "Item history",
    rankingsTitle: "The server's best.",
    topCharacters: "Top characters",
    eventRankings: "Event rankings",
    auctionNav: "Auctions",
    auctionTitle: "Running item auctions.",
    auctionReadOnlyHint: "Read-only: bidding stays in the game — type /auction in chat.",
    auctionOffline: "Auctions are unavailable: the server didn't answer.",
    auctionOff: "Item auctions are turned off on this season.",
    auctionHidden: "Public auctions are hidden by the host.",
    auctionNone: "No active auctions right now.",
    auctionHighestBid: "Highest bid",
    auctionStartBid: "Starting price",
    auctionBids: "Bids",
    auctionEnds: "Ends",
    auctionSeller: "Seller",
    auctionSkill: "Skill",
    auctionLuck: "Luck",
    auctionOption: "Opt",
    auctionExcellent: "Excellent",
    hallOfFame: "Hall of Fame",
    inProgress: "In progress",
    month: "Month",
    wins: "Wins",
    banReason: "Reason",
    banEnds: "Ends",
    banPermanent: "Permanent",
    dropsNav: "Drops",
    dropsTitle: "What monsters drop.",
    dropsHint: "Configured drop groups: chance per kill",
    rank: "#",
    character: "Character",
    className: "Class",
    resets: "Resets",
    masterShort: "Master",
    score: "Score",
    games: "Games",
    dropGroup: "Drop group",
    chance: "Chance",
    monsterLevel: "Monster level",
    monster: "Monster",
    items: "Items",
    anyMonster: "Any",
    noUpcoming: "No event starts in the next 24 hours.",
    noRanking: "No entries yet.",
    partUnavailable: "Unavailable right now.",
    detailsOffline: "Rankings, schedule and drops are unavailable: the server didn't answer. Nothing below is shown from memory.",
    yourTime: "Your local time",
    eventTimes: "%s Sydney (%s your time)",
    accountNav: "Account",
    accountTitle: "Your game account.",
    registerTitle: "Create an account",
    loginName: "Account name (3–10 letters or digits)",
    password: "Password (3–20 characters)",
    email: "Add an e-mail address later on your account page: you confirm it with a code sent to it.",
    registerButton: "Create account",
    googleTitle: "Sign in with Google",
    googleOff: "Google sign-in isn't set up on this server.",
    googleNew: "No game account uses this Google address yet. Choose an account name and a game password:",
    googleLinked: "Your game account:",
    newPassword: "New game password (optional)",
    setPassword: "Set new password",
    registered: "Account created. You can enter the game now.",
    passwordChanged: "Your new game password is set.",
    networkError: "The server didn't answer. Try again in a moment.",
    contact: "Community:",
    realm: "Server",
    events: "Events",
    world: "World",
    start: "Get started",
    account: "Create account",
    eyebrow: "A world worth returning to",
    hero: "Your legend.\nYour next chapter.",
    intro:
      "Gather your party, explore the world, and begin a new adventure. Your journey starts here.",
    play: "Enter the game →",
    explore: "Explore the server",
    moreNav: "More",
    downloadClient: "Download PC client",
    browser: "Play directly in your browser with the game launcher.",
    live: "LIVE REALM",
    refresh: "Refresh ↻",
    source: "Direct from the game server",
    realmTitle: "Know your realm.",
    server: "Server",
    seasonChoice: "Season",
    seasonAll: "All",
    seasonHint: "Each world plays one season. Pick yours here, then pick the same world in the game's server list.",
    worldOpenNow: "Open",
    worldOpensAt: "Opens",
    worldLockedNotice: "World opens at %s (Sydney time).",
    truth:
      "Rates and rules reflect the running server. No estimated statistics.",
    eventsTitle: "Events",
    eventTitle: "Answer the call.",
    eventHint: "Configured event rules · times are not estimated",
    worldTitle: "Find your place in the world.",
    classes: "Character classes",
    maps: "Explore the maps",
    search: "Search maps…",
    adventure: "The journey begins with you",
    startTitle: "Step into your next adventure.",
    create: "Create your account",
    createText: "Register through the game launcher’s account portal.",
    choose: "Choose your path",
    chooseText:
      "Sign in on the website and click Play now to go straight to server choice, or open the browser client directly.",
    download: "Take the realm with you",
    downloadText:
      "One download for Windows, Ubuntu and macOS. Unzip it and run Start HNMO.bat (Windows), start-hnmo.sh (Ubuntu), or unzip HNMO-macos.zip and open Start HNMO.app (macOS).",
    downloadLink: "Download HNMO →",
    marketNav: "Item Market",
    marketTitle: "Escrow Item Market",
    marketHint: "Safe player-to-player escrow market in-game (Shift+T) and on the website. Bought items arrive in your escrow mailbox in-game.",
    marketOffline: "Item Market data is unavailable: the server didn't answer.",
    marketOff: "Item Market is turned off on this server.",
    marketNone: "No items listed right now.",
    marketServer: "Server",
    arenaNav: "Arena",
    arenaTitle: "Arena rankings",
    arenaHint: "Ranked 1v1 duels in the HNMO Arena: everyone plays the same arena character of their class. This week counts from Monday, Sydney time.",
    arenaWeek: "This week",
    arenaAllTime: "All time",
    arenaRank: "#",
    arenaPlayer: "Player",
    arenaClass: "Class",
    arenaRating: "Rating",
    arenaWinsLosses: "Wins / losses",
    arenaNone: "No ranked duels yet.",
    arenaGuildWar: "Guild war (this week)",
    arenaGuild: "Guild",
    arenaGuildChampion: "Guild war champion of the week: {guild}",
    arenaGuildNone: "No guild war this week yet.",
    marketFees: "One-off fees per account on each season's market: buying {buy}, selling {sell}; every sale pays a {tax}% tax.",
    marketItem: "Item",
    marketSeller: "Seller",
    marketPrice: "Price",
    marketExpires: "Expires (Sydney)",
    jbNav: "Jewel Bank",
    jbTitle: "Jewel Bank & Master Skill Clear",
    jbTitleClassic: "Jewel Bank",
    jbHint: "Deposit Bless, Soul, Life, Creation, Chaos, and more per account (Shift+B in-game) and withdraw in-game or on your account page. Clear master skill points via Shift+B, /clearmaster, or Resets.",
    jbHintClassic: "Deposit Bless, Soul, Life, Creation, Chaos, and more per account (Shift+B in-game) and withdraw in-game or on your account page.",
    jbOffline: "Jewel Bank data is unavailable.",
    jbOff: "Jewel Bank is turned off on this server.",
    jbNone: "No jewels configured.",
    jbJewel: "Jewel",
    jbCap: "Account Limit",
    cuNav: "Today's Cap",
    cuTitle: "Catch-up Level & Reset Cap",
    cuHint: "Server-wide daily progression limit so late starters can catch up. Updates in Sydney time.",
    cuOffline: "Catch-up cap status is unavailable.",
    cuOff: "Catch-up cap is turned off on this server.",
    cuLevelCap: "Today's level cap: Lv.%s / %s",
    cuResetCap: "Today's daily reset limit: %s",
    cuUnlockedBy: "Unlocked by %s (+%s/day in Sydney time).",
    cuWaiting: "Starts rising +%s/day once the first player reaches Lv.%s.",
    cuNextRise: "Next Sydney day rise: %s",
    spNav: "Season Plan",
    spTitle: "Season Progression Timeline",
    spHint: "Features unlock in stages (+9 cap -> Master -> Harmony -> Wing 2 -> Fenrir -> 380 Items -> Wing 3) when their date arrives or condition is met.",
    spOffline: "Season Plan timeline is unavailable.",
    spOff: "Season Plan progressive lock is turned off on this server.",
    spOpen: "OPEN",
    spLocked: "LOCKED",
    leftoversNav: "Leftovers & Exchange",
    leftoversTitle: "Combining leftovers & surplus exchange",
    leftoversRecipesTitle: "Upgrade recipes (Shift+O)",
    leftoversOffersTitle: "Surplus material exchange",
    leftoversEmpty: "Combining leftovers & surplus exchange is not enabled yet.",
    leftoversCapNote: "Season box upgrade cap: +%s (in-game Shift+O or NPC %s)",
    leftoversRecipeCol: "Recipe",
    leftoversInputsCol: "Required items",
    leftoversRateCol: "Rate / Zen",
    leftoversOfferCol: "Offer",
    leftoversNeedCol: "Surplus item",
    leftoversRewardCol: "Reward",
    mountsNav: "Mount chain",
    mountsTitle: "Mount chain & collection",
    mountsEmpty: "Mount chain is not enabled yet.",
    mountsNote: "Golden Bosses drop +%s Shards (%s% chance) · %s collector accounts (in-game Shift+U)",
    mountsTierCol: "Mount",
    mountsReqCol: "Recipe / Material",
    mountsBonusCol: "PvE Bonus",
    mountsOwnersCol: "Collectors",
    partySpotsNav: "Auto-Party spots",
    partySpotsTitle: "Auto-Party hunting spots & /partypass",
    partySpotsEmpty: "Party Options (/partypass & Auto-Party) is not enabled yet.",
    partySpotsNote: "Type /partypass PASS or press P in-game to join open spot parties (%s preset spots)",
    partySpotsLeaderCol: "Leader",
    partySpotsSpotCol: "Hunting spot",
    partySpotsMembersCol: "Members",
    partySpotsModeCol: "Access",
    partySpotsOpen: "Auto-join",
    partySpotsLocked: "Password (/partypass)",
    partySpotsNone: "No hunting spot parties recruiting right now.",
    newsNav: "News",
    newsTitle: "News & announcements",
    newsHint: "Latest patch notes, maintenance schedules (Sydney time), and realm events posted by staff.",
    newsPinned: "Pinned",
    newsEmpty: "No announcements published yet.",
    newsOffline: "News feed is unavailable: the server didn't answer.",
    newsOff: "News feed is switched off on this server.",
    newsAtSydney: "%s Sydney",
    footer: "Live game data. English & Tiếng Việt.",
    top: "Back to top ↑",
    unavailable: "Game data is unavailable. Start the game server and refresh.",
    loading: "Connecting to the realm…",
    online: "Connected",
    offline: "Unavailable",
    players: "Players online / capacity",
    experience: "Experience rate",
    maxLevel: "Maximum level",
    maxMaster: "Maximum master level",
    characters: "Characters per account",
    party: "Maximum party size",
    master: "Master experience",
    level: "Level",
    duration: "Duration (minutes)",
    capacity: "Player limit",
    fee: "Entrance fee",
    required: "Required level",
    empty: "No entries supplied by this server.",
    updated: "Updated",
    all: "Server",
    dropRateLabel: "Drop rate",
    zenRateLabel: "Zen rate",
    pvpAccessLabel: "PvP / Access",
    vipOnlyBadge: "VIP only",
    openAccessBadge: "All accounts",
    mapsRate: "Map experience",
    nameFallback: "Unnamed",
    noSchedule:
      "Event schedules and global rankings are not supplied by this feed.",
    realmRulesTitle: "Key realm rules",
  },
  vi: {
    missionsNav: "Nhiệm vụ",
    missionsTitle: "Nhiệm vụ hôm nay",
    missionsHint: "Hoàn thành trong trò chơi và nhận thưởng trong cửa sổ nhiệm vụ (J). Nhiệm vụ hằng ngày bắt đầu lại mỗi ngày, nhiệm vụ hằng tuần vào thứ Hai.",
    missionsDaily: "Hằng ngày",
    missionsWeekly: "Hằng tuần",
    missionsReset: "Nhiệm vụ ngày mới sau",
    missionsOffline: "Không xem được nhiệm vụ: server không trả lời.",
    missionsNone: "Hiện chưa có nhiệm vụ nào.",
    missionsReward: "Phần thưởng",
    missionsStreak: "Hoàn thành nhiệm vụ ngày nhiều ngày liên tục: mỗi %d ngày được thưởng thêm (%s).",
    missionsCap: "Xu kiếm được (thời gian trực tuyến, mốc cấp độ, mời bạn, lịch đăng nhập): tối đa %d mỗi ngày cho mỗi tài khoản.",
    newNav: "Bắt đầu chơi",
    newTitle: "Nửa giờ đầu tiên",
    newHint: "Nhân vật mới nhận quà tân thủ khi đăng nhập lần đầu và có hướng dẫn trong trò chơi (Y): mỗi bước có phần thưởng, xong hết được thêm phần thưởng cuối. Bạn có thể bỏ qua bất cứ lúc nào.",
    newKit: "Quà tân thủ",
    newKitPerAccount: "Một lần mỗi tài khoản, cho nhân vật mới đầu tiên.",
    newKitPerCharacter: "Cho mỗi nhân vật mới.",
    newKitMoneyPerAccount: "%s: một lần mỗi tài khoản, cho nhân vật mới đầu tiên.",
    newKitAll: "Mọi lớp",
    newKitPoints: "%d điểm cộng thêm",
    newKitBuff: "%s trong %d phút",
    newKitBuffPlain: "Bùa tăng kinh nghiệm trong %d phút",
    newSkill: "kỹ năng",
    newLuck: "may mắn",
    newStack: "chồng %d",
    newSteps: "Các bước hướng dẫn",
    newOptional: "không bắt buộc",
    newFinal: "Khi xong mọi bước",
    newOffline: "Không xem được hướng dẫn tân thủ: server không trả lời.",
    newOff: "Server này đang tắt hướng dẫn tân thủ và quà tân thủ.",
    newLevel: "Nhân vật tới cấp %d cũng được tính là mới.",
    newGiftsPerAccount: "Mỗi tài khoản nhận quà của hướng dẫn một lần.",
    bossesNav: "Boss thế giới",
    bossesTitle: "Boss thế giới",
    bossesHint: "Các boss mạnh xuất hiện theo lịch (giờ Sydney; giờ của bạn trong ngoặc). Mọi người gây sát thương đều được chia thưởng theo hạng: top 3, top 10, người đủ sát thương và đòn cuối. Không gây sát thương thì không có thưởng. Hạ boss được điểm săn boss cho bảng xếp hạng tuần.",
    bossesOffline: "Không xem được boss thế giới: server không trả lời.",
    bossesNone: "Hiện chưa có boss thế giới nào.",
    bossesOff: "Boss thế giới đang tắt trên server này.",
    bossesNext: "Lần xuất hiện tới",
    bossesIn: "sau",
    bossesYourTime: "Giờ của bạn",
    bossesAt: "Lúc",
    bossesAlive: "Đang ở trên bản đồ — rời đi sau",
    bossesMap: "Bản đồ",
    bossesTimes: "Mỗi ngày lúc",
    bossesEvery: "Mỗi %d giờ từ",
    bossesDays: "Vào",
    bossesRewardTop1: "Hạng 1",
    bossesRewardTop2: "Hạng 2",
    bossesRewardTop3: "Hạng 3",
    bossesRewardTop10: "Hạng 4–10",
    bossesRewardParticipation: "Mọi người có ít nhất %s% sát thương",
    bossesRewardLastHit: "Đòn cuối",
    bossesLastKill: "Lần hạ gần nhất",
    bossesLeft: "đã rời đi mà không bị hạ",
    bossesLastHit: "đòn cuối",
    bossesNews: "Thông báo",
    bossesWeek: "Xếp hạng tuần này",
    bossesWeekEnds: "Tuần kết thúc sau",
    bossesLastWeek: "Người thắng tuần trước",
    guildsNav: "Bang hội",
    guildsTitle: "Cấp bang hội và bảng xếp hạng tuần",
    guildsHint: "Thành viên nâng cấp bang hội bằng cách chơi: quái vật, sự kiện, boss thế giới, nhiệm vụ, thời gian trong trò chơi và công thành. Mỗi cấp cho thành viên đang chơi một hiệu ứng nhỏ. Mỗi thứ Hai lúc 00:00 (giờ Sydney) các bang đứng đầu tuần nhận thưởng cho mọi thành viên.",
    guildsOffline: "Không xem được bang hội: server không trả lời.",
    guildsOff: "Cấp bang hội đang tắt trên server này.",
    guildsLadder: "Bảng xếp hạng tuần này",
    guildsLastWeek: "Bang thắng tuần trước",
    guildsWeekOf: "Tuần từ",
    guildsAll: "Bang hội theo cấp",
    guildsSieges: "Kết quả công thành",
    guildsNoSieges: "Chưa có bang nào thắng công thành.",
    guildsLevels: "Cấp và hiệu ứng",
    guildsGuild: "Bang hội",
    guildsLevel: "Cấp",
    guildsPoints: "Điểm",
    guildsXp: "KN bang hội",
    guildsMembers: "Thành viên",
    guildsCoins: "Xu mỗi người",
    guildsBuff: "Hiệu ứng",
    guildsNone: "Chưa có bang nào có điểm.",
    guildsNoBuff: "không có",
    guildsExp: "KN",
    guildsZen: "zen từ quái vật",
    guildsDefense: "phòng thủ",
    guildsRewards: "Thưởng thứ Hai cho mỗi thành viên",
    guildsMaster: "bang chủ được thêm %d",
    guildsSources: "KN bang hội",
    guildsCap: "tối đa %d mỗi ngày cho mỗi thành viên",
    guildsWeekEnds: "Tuần kết thúc sau",
    guildsSourceMonsterKill: "một quái vật",
    guildsSourceEventFinish: "hoàn thành một sự kiện",
    guildsSourceEventWin: "thắng một sự kiện",
    guildsSourceWorldBossKill: "hạ một boss thế giới",
    guildsSourceWorldBossDamage: "mỗi % sát thương lên boss thế giới",
    guildsSourceMission: "một nhiệm vụ",
    guildsSourceOnlineTime: "mỗi %d phút trong trò chơi",
    guildsSourceCastleSiege: "thắng công thành",
    communityNav: "Cộng đồng",
    communityTitle: "Tham gia cộng đồng",
    communityHint: "Trò chuyện với người chơi khác, biết sự kiện sớm nhất và nhận xu miễn phí: một lần khi liên kết tài khoản với Discord, một lần khi tham gia nhóm Zalo. Sự kiện cộng đồng tặng thưởng cho người nhập mã hoặc người thắng.",
    communityJoin: "Tham gia:",
    communityCoins: "Cách nhận xu",
    communityEvents: "Sự kiện cộng đồng",
    communityHighlights: "Nổi bật gần đây",
  communitySeeAll: "Xem tất cả",
    communityNoEvents: "Hiện không có sự kiện cộng đồng nào.",
    communityNoHighlights: "Chưa có gì: đồ hiếm, boss thế giới và tin bang hội sẽ hiện ở đây.",
    communityOffline: "Mục cộng đồng tạm thời không có: server không trả lời.",
    communityOff: "Phần thưởng cộng đồng đang tắt trên server này.",
    communityDiscordHow: "Discord: tham gia server, mở cửa sổ cộng đồng (K) trong trò chơi, lấy mã liên kết rồi gõ /link MÃ trong Discord. Bạn nhận %s một lần.",
    communityZaloHow: "Zalo: tham gia nhóm, yêu cầu trong cửa sổ cộng đồng (K) và đăng mã nhận được vào nhóm. Quản trị viên duyệt và bạn nhận %s một lần.",
    communityCodeHow: "Nhập mã sự kiện trong cửa sổ cộng đồng (K), một lần mỗi tài khoản.",
    communityWinnersHow: "Người thắng",
    communityReward: "Phần thưởng",
    communityOpen: "Đang diễn ra",
    communityUpcoming: "Bắt đầu",
    communityEnded: "Đã kết thúc",
    communityUntil: "đến",
    racesNav: "Đua top",
    racesTitle: "Đua top",
    racesHint: "Đua với người chơi khác theo ngày, tuần hoặc tháng: reset, cấp, săn boss, sự kiện và nhiều hơn nữa, có cuộc đua theo từng lớp. Các hạng cao nhất nhận xu và vật phẩm, trả một lần khi cuộc đua kết thúc. Trong trò chơi: cửa sổ đua top (Shift+D).",
    racesRunning: "Đang diễn ra",
    racesNone: "Hiện không có cuộc đua top nào.",
    racesUpcoming: "Cuộc đua sắp tới",
    racesHistory: "Người thắng trước đây",
    racesNoHistory: "Chưa có cuộc đua nào kết thúc.",
    racesOffline: "Mục đua top tạm thời không có: server không trả lời.",
    racesOff: "Đua top đang tắt trên server này.",
    racesEnds: "Kết thúc sau %s",
    racesEndsAt: "%s giờ Sydney (%s giờ của bạn)",
    racesStarts: "Bắt đầu %s giờ Sydney (%s giờ của bạn)",
    racesPrizes: "Phần thưởng",
    racesMinimum: "Cần ít nhất %s để nhận thưởng.",
    racesNobody: "Chưa có ai.",
    racesNobodyTook: "không có ai tham gia",
    racesRank: "Hạng %d",
    racesRanks: "Hạng %d-%d",
    racesPlayer: "Người chơi",
    racesValue: "Giá trị",
    racesAll: "mọi lớp nhân vật",
    racesOnly: "chỉ %s",
    racesPerClass: "mỗi lớp một bảng",
    racesGuilds: "bang hội (mọi thành viên đều nhận thưởng)",
    racesDaily: "hằng ngày",
    racesWeekly: "hằng tuần",
    racesMonthly: "hằng tháng",
    racesCustom: "ngày đặc biệt",
    racesKindResetsGained: "Số lần reset",
    racesKindLevelsGained: "Số cấp tăng",
    racesKindLevelReached: "Cấp cao nhất đạt được",
    racesKindBossHuntPoints: "Điểm săn boss",
    racesKindPkKills: "Số lần hạ người chơi (PK)",
    racesKindEventWins: "Số lần thắng sự kiện",
    racesKindGuildPoints: "Điểm bang hội",
    racesKindMonsterKills: "Số quái bị hạ",
    racesKindOnlineMinutes: "Số phút trong trò chơi",
    racesClass0: "Phù Thủy",
    racesClass1: "Chiến Binh",
    racesClass2: "Tiên Nữ",
    racesClass3: "Đấu Sĩ",
    racesClass4: "Chúa Tể",
    racesClass5: "Thuật Sĩ",
    racesClass6: "Thiết Binh",
    giftNav: "Mã quà tặng",
    giftTitle: "Mã quà tặng",
    giftHint: "Gift code tặng coin, zen và vật phẩm. Nhập trong game bằng /code MÃ trong khung chat hoặc trong cửa sổ Gift code (cửa sổ cộng đồng K, hoặc menu \"thêm\" trên màn hình cảm ứng), hoặc trên trang tài khoản với tên tài khoản và mật khẩu. Mỗi mã có điều kiện riêng: thời gian (giờ Sydney), số lượt, một lần mỗi tài khoản hoặc mỗi nhân vật, cấp hoặc lớp nhân vật.",
    giftAccountLink: "Nhập mã trên trang tài khoản",
    giftNone: "Hiện chưa có gift code công khai: hãy theo dõi bài đăng cộng đồng.",
    giftOffline: "Mục gift code tạm thời không có: server không trả lời.",
    giftOff: "Gift code đang tắt trên server này.",
    giftUntil: "đến %s giờ Sydney (%s giờ của bạn)",
    giftFrom: "từ %s giờ Sydney (%s giờ của bạn)",
    giftLeft: "còn %s lượt",
    giftPerAccount: "một lần mỗi tài khoản",
    giftPerCharacter: "một lần mỗi nhân vật",
    giftLevels: "cấp %s",
    giftNoWebsite: "Trên server này, mã chỉ nhập được trong game.",
    resetsNav: "Reset",
    resetsTitle: "Xếp hạng reset và relife",
    resetsHint: "Số lần reset trong tháng (giờ Sydney) và relife (đại reset). Reset ở NPC reset hoặc bằng /reset, xem điều kiện lần tiếp theo bằng /reset info, relife bằng /relife, hoặc để server tự reset khi treo máy offline bằng /uythac on. Bạn cũng có thể reset, cộng hoặc tẩy điểm và bật/tắt ủy thác reset trên trang tài khoản.",
    resetsAccountLink: "Reset trên trang tài khoản",
    resetsMonth: "Tháng này (%s)",
    resetsPrevious: "Tháng trước (%s)",
    resetsRelifes: "Relife",
    resetsRules: "Các mức reset",
    resetsNone: "Chưa có lần reset nào.",
    resetsNoRelifes: "Chưa có relife nào.",
    resetsOffline: "Bảng xếp hạng reset tạm thời không có: server không trả lời.",
    resetsOff: "Hệ thống reset đang tắt trên server này.",
    resetsCount: "Reset",
    resetsRelifeCount: "Relife",
    resetsTierRange: "Reset %s",
    resetsTierLine: "cấp %s · %s · %s điểm (%s) · %s mỗi ngày",
    resetsModeTotal: "tổng",
    resetsModeAdd: "cộng thêm",
    resetsModeKeep: "giữ nguyên",
    resetsNoLimit: "không giới hạn",
    resetsFree: "miễn phí",
    resetsVipLine: "VIP: giảm %s cấp, giảm %s% zen, giảm %s% coin, thêm %s lần reset mỗi ngày.",
    resetsRelifeLine: "Relife sau %s lần reset ở cấp %s: %s; giữ %s% số reset, +%s điểm vĩnh viễn mỗi relife, tối đa %s.",
    bossesNoEntries: "Chưa có ai.",
    bossesRankBossHunt: "Săn boss",
    bossesRankBloodCastle: "Huyết Lâu",
    bossesRankDevilSquare: "Quảng Trường Quỷ",
    bossesRankChaosCastle: "Hỗn Nguyên Lâu",
    bossesCastleSiege: "Đội thắng công thành",
    bossesCastleSiegeText: "Mỗi thành viên của bang thắng công thành nhận %d xu vào cuối tuần.",
    bossesPrizes: "Giải thưởng tuần (top 10)",
    bossesRank: "Hạng",
    bossesName: "Nhân vật",
    bossesDamage: "Sát thương",
    bossesPoints: "Điểm",
    bossesCoins: "Xu",
    calculatorNav: "Tính chỉ số",
    buildPlannerNav: "Bảng tính chỉ số",
    phoneNav: "Điện thoại",
    phoneTitle: "Chơi trên điện thoại",
    phoneIntro: "Trò chơi chạy trong trình duyệt của điện thoại và cài lên màn hình chính như một ứng dụng; không cần tải gì.",
    phoneOpen: "Mở trò chơi",
    phoneOpenText: "Trên điện thoại, mở địa chỉ trang này bằng Chrome (Android) hoặc Safari (iPhone) rồi bấm Chơi.",
    phoneInstall: "Thêm vào màn hình chính",
    phoneInstallText: "Android, Chrome: menu ⋮, rồi \"Thêm vào màn hình chính\" hoặc \"Cài đặt ứng dụng\". iPhone, Safari: nút chia sẻ, rồi \"Thêm vào MH chính\". Sau đó mở toàn màn hình từ biểu tượng.",
    phoneControls: "Chơi màn hình ngang",
    phoneControlsText: "Xoay ngang điện thoại. Chạm để đi, nút ⚔ đánh quái vật gần nhất, các nút 1–5 và Q W E R dùng kỹ năng và bình thuốc, ⋯ mở các cửa sổ khác (bang hội, bạn bè, nhiệm vụ, cửa hàng) và ⛶ để toàn màn hình.",
    scheduleNav: "Lịch sự kiện",
    levels: "cấp",
    levelRange: "Cấp nhân vật",
    minutes: "Phút",
    feeShort: "Phí",
    eventPlayers: "Người",
    showAll: "Xem tất cả",
    showMore: "Xem thêm",
    showLess: "Thu gọn",
    scheduleTitle: "Bắt đầu trong 24 giờ tới.",
    ttAll: "Tất cả",
    ttEvents: "Sự kiện",
    ttInvasions: "Xâm lăng",
    ttBosses: "Boss",
    ttColName: "Sự kiện / Boss",
    ttColSydney: "Giờ tới (Sydney)",
    ttColLocal: "Giờ máy bạn",
    ttColCountdown: "Trạng thái",
    ttColMap: "Bản đồ",
    ttColDrops: "Vật phẩm rơi",
    ttColSchedule: "Hàng ngày (Sydney)",
    ttActive: "Đang diễn ra",
    ttNone: "Không có mục nào trong danh mục này.",
    ttOffline: "Chưa tải được bảng lịch đầy đủ hoặc tính năng đang tắt.",
    ttGmWinners: "Người thắng Truy tìm GM gần đây",
    luckyNav: "Con số may mắn",
    luckyTitle: "Quay số may mắn hàng ngày.",
    luckyOffline: "Tính năng Con số may mắn hiện đang tắt hoặc server chưa trả lời.",
    luckyDate: "Ngày",
    luckyWinning: "Số trúng",
    luckyWinners: "Người trúng",
    luckyNone: "Chưa có kỳ quay nào.",
    luckyExact: "đúng số",
    luckyFee: "Phí",
    luckyFree: "Miễn phí",
    marriageNav: "Kết hôn",
    marriageTitle: "Các cặp đôi trong lục địa.",
    marriageOffline: "Tính năng Kết hôn hiện đang tắt hoặc server chưa trả lời.",
    marriagePair: "Cặp đôi",
    marriageCoupleTitle: "Danh hiệu",
    marriageDate: "Ngày cưới (Sydney)",
    marriageDays: "Số ngày",
    marriageNone: "Chưa có cặp đôi nào kết hôn.",
    rankingsNav: "Xếp hạng",
    itemHistoryNav: "Lịch sử vật phẩm",
    rankingsTitle: "Những người mạnh nhất.",
    topCharacters: "Nhân vật hàng đầu",
    eventRankings: "Xếp hạng sự kiện",
    auctionNav: "Đấu giá",
    auctionTitle: "Đấu giá vật phẩm đang diễn ra.",
    auctionReadOnlyHint: "Chỉ xem: đặt giá thực hiện trong game — gõ /auction trong khung chat.",
    auctionOffline: "Chưa lấy được danh sách đấu giá: server không trả lời.",
    auctionOff: "Đấu giá vật phẩm đang tắt ở season này.",
    auctionHidden: "Đấu giá công khai đang được chủ server ẩn.",
    auctionNone: "Hiện chưa có phiên đấu giá nào.",
    auctionHighestBid: "Giá cao nhất",
    auctionStartBid: "Giá khởi điểm",
    auctionBids: "Lượt đặt",
    auctionEnds: "Kết thúc",
    auctionSeller: "Người bán",
    auctionSkill: "Kỹ năng",
    auctionLuck: "May mắn",
    auctionOption: "Opt",
    auctionExcellent: "Hoàn hảo",
    hallOfFame: "Bảng Vàng",
    inProgress: "Đang diễn ra",
    month: "Tháng",
    wins: "Số lần",
    banReason: "Lý do",
    banEnds: "Kết thúc",
    banPermanent: "Vĩnh viễn",
    dropsNav: "Rơi đồ",
    dropsTitle: "Quái vật rơi gì.",
    dropsHint: "Nhóm rơi đồ đã cấu hình: tỷ lệ mỗi lần hạ quái",
    rank: "#",
    character: "Nhân vật",
    className: "Lớp",
    resets: "Reset",
    masterShort: "Master",
    score: "Điểm",
    games: "Số trận",
    dropGroup: "Nhóm rơi đồ",
    chance: "Tỷ lệ",
    monsterLevel: "Cấp quái",
    monster: "Quái vật",
    items: "Vật phẩm",
    anyMonster: "Mọi quái",
    noUpcoming: "Không có sự kiện nào bắt đầu trong 24 giờ tới.",
    noRanking: "Chưa có dữ liệu.",
    partUnavailable: "Tạm thời chưa có.",
    detailsOffline: "Chưa lấy được xếp hạng, lịch và rơi đồ: server không trả lời. Không hiển thị số liệu cũ.",
    yourTime: "Giờ địa phương của bạn",
    eventTimes: "%s giờ Sydney (%s giờ của bạn)",
    accountNav: "Tài khoản",
    accountTitle: "Tài khoản trò chơi của bạn.",
    registerTitle: "Tạo tài khoản",
    loginName: "Tên tài khoản (3–10 chữ hoặc số)",
    password: "Mật khẩu (3–20 ký tự)",
    email: "Bạn có thể thêm e-mail sau ở trang tài khoản: e-mail được xác nhận bằng mã gửi tới hộp thư.",
    registerButton: "Tạo tài khoản",
    googleTitle: "Đăng nhập bằng Google",
    googleOff: "Server này chưa bật đăng nhập bằng Google.",
    googleNew: "Chưa có tài khoản game nào dùng địa chỉ Google này. Hãy chọn tên tài khoản và mật khẩu game:",
    googleLinked: "Tài khoản game của bạn:",
    newPassword: "Mật khẩu game mới (không bắt buộc)",
    setPassword: "Đặt mật khẩu mới",
    registered: "Đã tạo tài khoản. Bạn có thể vào trò chơi ngay.",
    passwordChanged: "Đã đặt mật khẩu game mới.",
    networkError: "Server chưa trả lời. Hãy thử lại sau ít phút.",
    contact: "Cộng đồng:",
    realm: "Server",
    events: "Sự kiện",
    world: "Thế giới",
    start: "Bắt đầu",
    account: "Tạo tài khoản",
    eyebrow: "Thế giới luôn chờ bạn trở lại",
    hero: "Huyền thoại của bạn.\nHành trình mới.",
    intro:
      "Lập tổ đội, khám phá thế giới và bắt đầu cuộc phiêu lưu mới. Hành trình của bạn bắt đầu từ đây.",
    play: "Vào trò chơi →",
    explore: "Khám phá server",
    moreNav: "Thêm",
    downloadClient: "Tải bản PC",
    browser: "Chơi ngay trên trình duyệt thông qua trình khởi chạy.",
    live: "SERVER ĐANG CHẠY",
    refresh: "Làm mới ↻",
    source: "Dữ liệu trực tiếp từ server trò chơi",
    realmTitle: "Tìm hiểu server.",
    server: "Server",
    seasonChoice: "Phiên bản",
    seasonAll: "Tất cả",
    seasonHint: "Mỗi thế giới chơi một phiên bản. Chọn phiên bản ở đây, rồi chọn đúng thế giới đó trong danh sách server của game.",
    worldOpenNow: "Đang mở",
    worldOpensAt: "Mở lúc",
    worldLockedNotice: "Thế giới mở cửa lúc %s (giờ Sydney).",
    truth:
      "Tỷ lệ và quy tắc lấy từ server đang chạy. Không dùng số liệu ước tính.",
    eventsTitle: "Sự kiện",
    eventTitle: "Sẵn sàng thử thách.",
    eventHint: "Quy tắc sự kiện từ server · không ước tính giờ mở",
    worldTitle: "Tìm vị trí của bạn trong thế giới.",
    classes: "Lớp nhân vật",
    maps: "Khám phá bản đồ",
    search: "Tìm bản đồ…",
    adventure: "Hành trình bắt đầu cùng bạn",
    startTitle: "Bước vào cuộc phiêu lưu mới.",
    create: "Tạo tài khoản",
    createText: "Đăng ký tại trang tài khoản của trình khởi chạy trò chơi.",
    choose: "Chọn con đường của bạn",
    chooseText: "Đăng nhập trên website và bấm Chơi ngay để vào thẳng phần chọn server, hoặc mở trò chơi trực tiếp trên trình duyệt.",
    download: "Mang theo thế giới của bạn",
    downloadText:
      "Một bản tải cho Windows, Ubuntu và macOS. Giải nén rồi chạy Start HNMO.bat (Windows), start-hnmo.sh (Ubuntu), hoặc giải nén HNMO-macos.zip và mở Start HNMO.app (macOS).",
    downloadLink: "Tải HNMO →",
    marketNav: "Chợ vật phẩm",
    marketTitle: "Chợ vật phẩm an toàn",
    marketHint: "Mua bán vật phẩm qua kho giữ đồ trong game (phím Shift+T) và trên website. Đồ đã mua sẽ được chuyển vào Kho chợ trong game.",
    marketOffline: "Không xem được Chợ vật phẩm: server không trả lời.",
    marketOff: "Chợ vật phẩm đang tắt trên server này.",
    marketNone: "Hiện chưa có vật phẩm nào được rao bán.",
    marketServer: "Server",
    arenaNav: "Đấu trường",
    arenaTitle: "Bảng xếp hạng Đấu trường",
    arenaHint: "Đấu xếp hạng 1v1 ở Đấu trường HNMO: mọi người dùng nhân vật đấu trường giống nhau theo class. Tuần này tính từ thứ Hai, giờ Sydney.",
    arenaWeek: "Tuần này",
    arenaAllTime: "Mọi thời điểm",
    arenaRank: "#",
    arenaPlayer: "Người chơi",
    arenaClass: "Class",
    arenaRating: "Điểm",
    arenaWinsLosses: "Thắng / thua",
    arenaNone: "Chưa có trận xếp hạng nào.",
    arenaGuildWar: "Bang chiến (tuần này)",
    arenaGuild: "Bang",
    arenaGuildChampion: "Vô địch bang chiến tuần này: {guild}",
    arenaGuildNone: "Tuần này chưa có trận bang chiến.",
    marketFees: "Phí một lần cho mỗi tài khoản ở chợ từng season: mua {buy}, bán {sell}; mỗi lần bán đóng thuế {tax}%.",
    marketItem: "Vật phẩm",
    marketSeller: "Người bán",
    marketPrice: "Giá",
    marketExpires: "Hết hạn (Sydney)",
    jbNav: "Ngân hàng ngọc",
    jbTitle: "Ngân hàng ngọc & Tẩy điểm Master",
    jbTitleClassic: "Ngân hàng ngọc",
    jbHint: "Gửi Ngọc Ước Nguyện, Tâm Linh, Sinh Mệnh, Sáng Tạo, Hỗn Nguyên theo tài khoản (Shift+B trong game) và rút bất cứ lúc nào. Hỗ trợ tẩy hoàn điểm Master qua Shift+B, /clearmaster hoặc trang Reset.",
    jbHintClassic: "Gửi Ngọc Ước Nguyện, Tâm Linh, Sinh Mệnh, Sáng Tạo, Hỗn Nguyên theo tài khoản (Shift+B trong game) và rút bất cứ lúc nào.",
    jbOffline: "Không xem được Ngân hàng ngọc.",
    jbOff: "Ngân hàng ngọc đang tắt trên server này.",
    jbNone: "Chưa cấu hình loại ngọc nào.",
    jbJewel: "Loại ngọc",
    jbCap: "Giới hạn/Tài khoản",
    cuNav: "Giới hạn ngày",
    cuTitle: "Giới hạn cấp & Reset đuổi kịp",
    cuHint: "Giới hạn tiến độ theo ngày giúp người chơi mới dễ dàng đuổi kịp. Tự động tăng theo giờ Sydney.",
    cuOffline: "Không xem được giới hạn đuổi kịp.",
    cuOff: "Tính năng giới hạn đuổi kịp đang tắt trên server này.",
    cuLevelCap: "Giới hạn cấp hôm nay: Cấp %s / %s",
    cuResetCap: "Giới hạn reset hôm nay: %s lần",
    cuUnlockedBy: "Mở khóa bởi %s (+%s/ngày theo giờ Sydney).",
    cuWaiting: "Bắt đầu tăng +%s/ngày khi có người đầu tiên chạm cấp %s.",
    cuNextRise: "Lần tăng tiếp theo (Sydney): %s",
    spNav: "Lộ trình mùa",
    spTitle: "Lộ trình mở khóa mùa giải",
    spHint: "Tính năng mở dần theo từng giai đoạn (+9 -> Master -> Harmony -> Cánh C2 -> Sói Tinh -> Đồ 380 -> Cánh C3) theo ngày hoặc điều kiện server.",
    spOffline: "Không xem được Lộ trình mùa giải.",
    spOff: "Lộ trình khóa tính năng đang tắt trên server này.",
    spOpen: "ĐÃ MỞ",
    spLocked: "ĐANG KHÓA",
    leftoversNav: "Đổi đồ dư",
    leftoversTitle: "Nâng cấp đồ dư & Đổi nguyên liệu",
    leftoversRecipesTitle: "Công thức nâng hộp (Shift+O)",
    leftoversOffersTitle: "Gói đổi nguyên liệu dư",
    leftoversEmpty: "Tính năng Đổi đồ dư & Nâng hộp hiện đang tắt.",
    leftoversCapNote: "Giới hạn nâng hộp mùa hiện tại: +%s (mở Shift+O hoặc NPC %s)",
    leftoversRecipeCol: "Công thức",
    leftoversInputsCol: "Nguyên liệu cần",
    leftoversRateCol: "Tỉ lệ / Zen",
    leftoversOfferCol: "Gói đổi",
    leftoversNeedCol: "Vật phẩm dư",
    leftoversRewardCol: "Phần thưởng",
    mountsNav: "Thú cưỡi",
    mountsTitle: "Chuỗi thú cưỡi & Bộ sưu tập",
    mountsEmpty: "Tính năng Chuỗi thú cưỡi hiện đang tắt.",
    mountsNote: "Boss Hoàng Kim rơi +%s Mảnh (%s%) · %s tài khoản đã sưu tầm (mở Shift+U)",
    mountsTierCol: "Thú cưỡi",
    mountsReqCol: "Nguyên liệu nâng cấp",
    mountsBonusCol: "Hiệu ứng PvE",
    mountsOwnersCol: "Số chủ sở hữu",
    partySpotsNav: "Nhóm bãi săn",
    partySpotsTitle: "Tự động tìm nhóm & /partypass",
    partySpotsEmpty: "Tính năng Tổ đội nhanh hiện đang tắt.",
    partySpotsNote: "Gõ /partypass MATKHAU hoặc nhấn P trong game để tìm bãi (%s bãi gợi ý)",
    partySpotsLeaderCol: "Trưởng nhóm",
    partySpotsSpotCol: "Bãi săn",
    partySpotsMembersCol: "Thành viên",
    partySpotsModeCol: "Vào nhóm",
    partySpotsOpen: "Tự động vào",
    partySpotsLocked: "Mật khẩu (/partypass)",
    partySpotsNone: "Hiện chưa có nhóm nào đang tuyển ở bãi săn.",
    newsNav: "Tin tức",
    newsTitle: "Tin tức & Thông báo",
    newsHint: "Thông báo mới nhất, lịch bảo trì (giờ Sydney) và sự kiện server từ quản trị viên.",
    newsPinned: "Ghim",
    newsEmpty: "Hiện chưa có bài viết nào.",
    newsOffline: "Mục tin tức tạm thời không có: server không trả lời.",
    newsOff: "Mục tin tức đang tắt trên server này.",
    newsAtSydney: "%s giờ Sydney",
    footer: "Dữ liệu trò chơi trực tiếp. English & Tiếng Việt.",
    top: "Về đầu trang ↑",
    unavailable:
      "Chưa lấy được dữ liệu. Hãy khởi động server trò chơi rồi làm mới.",
    loading: "Đang kết nối server…",
    online: "Đã kết nối",
    offline: "Chưa kết nối",
    players: "Người chơi trực tuyến / sức chứa",
    experience: "Tỷ lệ kinh nghiệm",
    maxLevel: "Cấp độ tối đa",
    maxMaster: "Cấp master tối đa",
    characters: "Số nhân vật mỗi tài khoản",
    party: "Số thành viên tổ đội tối đa",
    master: "Kinh nghiệm master",
    realmRulesTitle: "Quy tắc server chính",
    level: "Cấp độ",
    duration: "Thời lượng (phút)",
    capacity: "Số người tối đa",
    fee: "Phí tham gia",
    required: "Cấp độ yêu cầu",
    empty: "Server chưa cung cấp mục nào.",
    updated: "Cập nhật",
    all: "Server",
    dropRateLabel: "Tỉ lệ rơi đồ",
    zenRateLabel: "Tỉ lệ rơi Zen",
    pvpAccessLabel: "PvP / Quyền vào",
    vipOnlyBadge: "Chỉ VIP",
    openAccessBadge: "Mọi tài khoản",
    mapsRate: "Kinh nghiệm bản đồ",
    nameFallback: "Chưa có tên",
    noSchedule:
      "Nguồn dữ liệu này chưa cung cấp lịch mở sự kiện và bảng xếp hạng toàn server.",
  },
};
type CopyKey = keyof typeof copy.en;
interface Named {
  name: string | null;
}
interface GameClass extends Named {
  id: number;
  requiredLevel: number;
}
interface GameMap extends Named {
  id: number;
  expMultiplier: number;
}
interface GameEvent extends Named {
  type?: string;
  typeName?: { en: string; vi: string };
  description: string | null;
  level: number;
  minimumLevel: number;
  maximumLevel: number;
  durationSeconds: number;
  capacity: number;
  entranceFee: number;
}
interface Realm {
  id: number;
  description?: string;
  season?: "s6" | "s9" | "classic" | "arena";
  /** The season whose own program sent this entry; empty for the main program (its worlds may be of another season). */
  program?: "s6" | "s9" | "classic" | "arena";
  vipOnly?: boolean;
  pvpEnabled?: boolean;
  players: number;
  capacity: number;
  experienceRate: number;
  masterExperienceRate: number;
  dropRate?: number;
  zenRate?: number;
  maximumLevel: number;
  maximumMasterLevel: number;
  maximumCharactersPerAccount: number;
  maximumPartySize: number;
  classes: GameClass[];
  maps: GameMap[];
  events: GameEvent[];
}
interface WorldServerEntry {
  id: number;
  players: number;
  capacity: number;
  isRunning: boolean;
}
interface WorldGroup {
  worldId: string;
  /** "s6" or "s9"; a server from before worlds had a season sends none (Season 6.3). */
  season?: string;
  /** As Realm.program. */
  program?: string;
  seasonBadge?: string;
  nameEn: string;
  nameVi: string;
  isRunning: boolean;
  isOpen: boolean;
  openingDateUtc: string | null;
  openingDateSydney: string;
  experienceMultiplier: number;
  experienceMultiplierMax?: number | null;
  dropMultiplier: number;
  dropMultiplierMax?: number | null;
  zenMultiplier: number;
  zenMultiplierMax?: number | null;
  eventPresetEn: string;
  eventPresetVi: string;
  totalPlayers: number;
  totalCapacity: number;
  servers: WorldServerEntry[];
}
interface Snapshot {
  updatedAt: string;
  worlds?: WorldGroup[];
  servers: Realm[];
}
let language: Language = "en";
try {
  const saved = localStorage.getItem("hnmo.language") ?? localStorage.getItem("website-language");
  language = saved === "vi" ? "vi" : "en";
} catch {
  /* Storage is optional. */
}
let snapshot: Snapshot | null = null;
let selected = "";
let seasonFilter = "all";
let selectedRealmSeason: "s6" | "s9" | "classic" | "arena" = (() => {
  const s = new URLSearchParams(location.search).get("season")?.trim().toLowerCase();
  return s === "s9" || s === "classic" || s === "arena" ? s : "s6";
})();
if (selectedRealmSeason !== "s6") seasonFilter = selectedRealmSeason;
function activeSeason(): "s6" | "s9" | "classic" | "arena" {
  if (seasonFilter === "s9" || seasonFilter === "classic" || seasonFilter === "arena" || seasonFilter === "s6") {
    return seasonFilter;
  }
  return selectedRealmSeason;
}
function seasonUrl(path: string, season = activeSeason()): string {
  return season && season !== "s6" ? `${path}?season=${encodeURIComponent(season)}` : path;
}
const seasonFeedRefreshers: (() => void)[] = [];
function refreshSeasonFeeds(): void {
  for (const fn of seasonFeedRefreshers) fn();
}
const REFRESH_MS = 30000;
// The Arena's name for "explore" promises its ladders; without them the usual name stands there.
let arenaLaddersShown = true;
function t(key: CopyKey): string {
  if (key === "explore" && !arenaLaddersShown) return copy[language].explore;
  return resolveWebsiteCopy(copy, language, activeSeason(), key);
}
function element(id: string): HTMLElement {
  return document.getElementById(id)!;
}
function node(tag: string, text: string, className = ""): HTMLElement {
  const item = document.createElement(tag);
  item.textContent = text;
  item.className = className;
  return item;
}
// The game's own Vietnamese texts (the web game's /data/lang/vi.json): class, event and other names the
// server sends only in English are shown with the game's Vietnamese name.
let gameVietnamese: Record<string, string> | null = null;
let gameVietnameseLoading = false;
function loadGameVietnamese(): void {
  if (gameVietnamese || gameVietnameseLoading) return;
  gameVietnameseLoading = true;
  fetch("/data/lang/vi.json", { cache: "force-cache" })
    .then((response) => (response.ok ? response.json() : null))
    .then((data: { texts?: Record<string, string> } | null) => {
      gameVietnamese = data?.texts ?? {};
      render();
      renderDetails();
      renderMissions();
      renderGiftCodes();
      renderPublicMilestones();
    })
    .catch(() => { gameVietnamese = {}; });
}

function localized(value: string | null): string {
  const parts = (value ?? "").split("||");
  if (language === "vi" && parts.length === 1 && parts[0]) {
    loadGameVietnamese();
    const game = gameVietnamese?.[parts[0]];
    if (game) return game;
  }
  const translated = parts
    .slice(1)
    .find(
      (part) =>
        part.startsWith(`${language}=`) ||
        part.startsWith(`${language}-${language === "vi" ? "VN" : "US"}=`),
    );
  return (
    translated?.slice(translated.indexOf("=") + 1) ||
    parts[0] ||
    t("nameFallback")
  );
}
function clear(id: string): HTMLElement {
  const target = element(id);
  target.replaceChildren();
  return target;
}
function current(): Realm | undefined {
  const servers = snapshot?.servers ?? [];
  const wanted = activeSeason();
  return servers.find((server) => String(server.id) === selected && (server.season ?? "s6") === wanted)
    ?? servers.find((server) => String(server.id) === selected);
}
/** Every season has servers with the same ids: a choice is the season and the id. */
function serverKey(season: string | undefined, id: number | string): string {
  return `${season ?? "s6"}:${id}`;
}
function empty(id: string): void {
  clear(id).append(node("p", t("empty"), "muted"));
}
function renderStats(realm: Realm): void {
  const stats = clear("stats");
  const season = realm.season ?? activeSeason();
  const hideMaster = shouldHideMasterForSeason(season);
  const accessLabel = realm.vipOnly ? `🔒 ${t("vipOnlyBadge")}` : t("openAccessBadge");
  const pvpLabel = realm.pvpEnabled === false ? "Non-PvP" : "PvP";
  const fields: [string, string][] = [
    [`${realm.players} / ${realm.capacity}`, t("players")],
    [`${realm.experienceRate}×`, t("experience")],
    [`${realm.dropRate ?? 1}×`, t("dropRateLabel")],
    [`${realm.zenRate ?? 1}×`, t("zenRateLabel")],
    [`${pvpLabel} · ${accessLabel}`, t("pvpAccessLabel")],
    [String(realm.maximumLevel), t("maxLevel")],
    [String(realm.maximumPartySize), t("party")],
    ...(hideMaster ? [] as [string, string][] : [
      [`${realm.masterExperienceRate}×`, t("master")] as [string, string],
      [String(realm.maximumMasterLevel), t("maxMaster")] as [string, string],
    ]),
    [String(realm.maximumCharactersPerAccount), t("characters")],
    [String(realm.maps.length), t("maps")],
  ];
  for (const [value, label] of fields) {
    const item = node("div", "", "stat");
    item.append(node("strong", value), node("span", label));
    stats.append(item);
  }
}
const PREVIEW_ROWS = 5;
const expandedEvents = new Set<string>();
const expandedTables = new Set<string>();
let showAllMaps = false;

function renderEvents(realm: Realm): void {
  const target = clear("event-list");
  // One card per event (its levels in a table), named from the server's translations.
  const groups = new Map<string, GameEvent[]>();
  for (const event of realm.events) {
    const key = event.type ?? localized(event.name).replace(/\s*\d+$/, "");
    groups.set(key, [...(groups.get(key) ?? []), event]);
  }
  for (const [key, levels] of groups) {
    const first = levels[0]!;
    // Without a server translation the type reads "ImperialGuardian": spaced out.
    const title = (first.typeName ? first.typeName[language] : key).replace(/([a-z])([A-Z])/g, "$1 $2");
    const card = node("article", "", "event");
    card.append(node("span", `${levels.length} ${t("levels")}`, "number"), node("h3", title));
    const table = document.createElement("table");
    table.className = "table";
    const head = document.createElement("tr");
    const withFee = levels.some((event) => event.entranceFee > 0);
    const labels = [t("level"), t("levelRange"), t("minutes"), t("eventPlayers"), ...(withFee ? [t("feeShort")] : [])];
    labels.forEach((label, index) => head.append(node("th", label, index === 0 ? "" : "num")));
    table.append(head);
    const extraRows: HTMLTableRowElement[] = [];
    const sorted = [...levels].sort((a, b) => a.level - b.level);
    const expanded = expandedEvents.has(key);
    sorted.forEach((event, rowIndex) => {
      const row = document.createElement("tr");
      const values: [string, string][] = [
        [String(event.level), "rank"],
        [`${event.minimumLevel}–${event.maximumLevel}`, "num"],
        [String(Math.round(event.durationSeconds / 60)), "num"],
        [String(event.capacity), "num"],
      ];
      if (withFee) values.push([event.entranceFee.toLocaleString(language), "num"]);
      values.forEach(([text, cls], colIndex) => {
        const td = node("td", text, cls);
        if (labels[colIndex]) td.dataset.label = labels[colIndex];
        row.append(td);
      });
      if (rowIndex >= PREVIEW_ROWS) {
        row.hidden = !expanded;
        extraRows.push(row);
      }
      table.append(row);
    });
    const wrap = node("div", "", "table-wrap");
    wrap.append(table);
    if (extraRows.length > 0) {
      const btn = node("button", t(expanded ? "showLess" : "showMore"), "secondary table-more") as HTMLButtonElement;
      btn.type = "button";
      btn.addEventListener("click", () => {
        const next = !expandedEvents.has(key);
        if (next) expandedEvents.add(key); else expandedEvents.delete(key);
        for (const r of extraRows) r.hidden = !next;
        btn.textContent = t(next ? "showLess" : "showMore");
      });
      wrap.append(btn);
    }
    card.append(wrap);
    target.append(card);
  }
  if (!realm.events.length) empty("event-list");
}
function renderMaps(): void {
  const realm = current();
  if (!realm) return;
  const query = (element("search") as HTMLInputElement).value.toLocaleLowerCase(
    language,
  );
  const maps = realm.maps.filter((map) =>
    localized(map.name).toLocaleLowerCase(language).includes(query),
  );
  const target = clear("maps");
  const extraRows: HTMLElement[] = [];
  const expanded = showAllMaps || query.length > 0;
  maps.forEach((map, index) => {
    const row = node("div", "", "map-row");
    row.append(
      node("span", localized(map.name)),
      node("small", `${map.expMultiplier}×`),
    );
    if (!query && index >= PREVIEW_ROWS) {
      row.hidden = !expanded;
      extraRows.push(row);
    }
    target.append(row);
  });
  if (extraRows.length > 0) {
    const btn = node("button", t(showAllMaps ? "showLess" : "showMore"), "secondary table-more") as HTMLButtonElement;
    btn.type = "button";
    btn.addEventListener("click", () => {
      showAllMaps = !showAllMaps;
      for (const r of extraRows) r.hidden = !showAllMaps;
      btn.textContent = t(showAllMaps ? "showLess" : "showMore");
    });
    target.append(btn);
  }
  if (!maps.length) empty("maps");
}
function renderHeroSeason(world: WorldGroup | undefined): void {
  const badge = document.getElementById("server-guide-season");
  if (badge) { badge.textContent = world?.seasonBadge ?? ""; badge.hidden = !world?.seasonBadge; }
  const targetSeason = parseLaunchSeason(world?.season) ?? activeSeason();
  for (const link of document.querySelectorAll<HTMLAnchorElement>("a[data-enter-game]")) {
    link.href = appendSeasonToUrl("/account.html?play=1", targetSeason);
  }
}

function render(): void {
  document.documentElement.lang = language;
  element("community").dataset.communityLinks = t("contact");
  element("social-links").dataset.communityLinks = t("communityJoin");
  showCommunityLinks();
  const isClassicCopy = activeSeason() === "classic";
  for (const item of document.querySelectorAll<HTMLElement>("[data-t]")) {
    const key = item.dataset.t as CopyKey;
    const resolvedKey = isClassicCopy && key === "jbTitle" ? "jbTitleClassic" : isClassicCopy && key === "jbHint" ? "jbHintClassic" : key;
    item.textContent = t(resolvedKey);
  }
  (element("search") as HTMLInputElement).placeholder = t("search");
  element("search").setAttribute("aria-label", t("search"));
  element("event-ranking").setAttribute("aria-label", t("eventRankings"));
  for (const lang of ["en", "vi"])
    element(lang).setAttribute("aria-pressed", String(language === lang));
  element("connection").textContent = t(snapshot ? "online" : "offline");
  element("notice").textContent = movingData !== null ? movingDataText(movingData, language === "vi") : snapshot ? "" : t("unavailable");
  const worldsContainer = clear("worlds-group");
  const select = element("server") as HTMLSelectElement;
  select.replaceChildren();
  const allWorlds = snapshot?.worlds ?? [];
  // The season choice only shows when there is one to make: worlds of more than one season.
  const seasons = [...new Set(allWorlds.map((world) => world.season ?? "s6"))];
  if (seasonFilter !== "all" && !seasons.includes(seasonFilter)) seasonFilter = "all";
  if (seasons.length > 1) {
    const picker = node("div", "", "season-picker");
    picker.setAttribute("role", "group");
    picker.setAttribute("aria-label", t("seasonChoice"));
    picker.title = t("seasonHint");
    picker.append(node("span", `${t("seasonChoice")}:`));
    for (const key of ["all", ...seasons]) {
      const choice = document.createElement("button");
      choice.type = "button";
      choice.dataset.season = key;
      choice.textContent = key === "all" ? t("seasonAll") : (allWorlds.find((world) => (world.season ?? "s6") === key)?.seasonBadge ?? key.toUpperCase());
      choice.setAttribute("aria-pressed", String(seasonFilter === key));
      choice.addEventListener("click", () => {
        const previousSeason = activeSeason();
        seasonFilter = key;
        if (key === "s6" || key === "s9" || key === "classic" || key === "arena") {
          selectedRealmSeason = key;
          const ofSeason = (snapshot?.servers ?? []).filter((server) => (server.season ?? "s6") === key);
          if (ofSeason.length > 0 && !ofSeason.some((server) => String(server.id) === selected)) selected = String(ofSeason[0].id);
        }
        render();
        if (activeSeason() !== previousSeason) refreshSeasonFeeds();
      });
      picker.append(choice);
    }
    worldsContainer.append(picker);
  }
  const worlds = allWorlds.filter((world) => seasonFilter === "all" || (world.season ?? "s6") === seasonFilter);
  if (worlds.length > 0) {
    for (const world of worlds) {
      const worldName = language === "vi" ? world.nameVi : world.nameEn;
      const optgroup = document.createElement("optgroup");
      optgroup.label = worldName;
      for (const srv of world.servers) {
        const option = new Option(`${worldName} · ${world.seasonBadge ?? "S6.3"} · ${t("all")} ${serverNumber(srv.id)}`, serverKey(world.season, srv.id));
        option.dataset.program = world.program ?? "";
        optgroup.append(option);
      }
      select.add(optgroup);

      const card = node("article", "", "world-card");
      const header = document.createElement("header");
      const title = document.createElement("strong");
      title.textContent = worldName;
      const seasonKey = parseLaunchSeason(world.season) ?? "s6";
      const season = node("span", world.seasonBadge ?? "S6.3", `season-badge season-${seasonKey}`);
      season.title = t("seasonHint");
      title.append(" ", season);
      const badge = node(
        "small",
        world.isOpen
          ? `${t("worldOpenNow")} · ${world.totalPlayers}`
          : `${t("worldOpensAt")} ${world.openingDateSydney}`,
      );
      header.append(title, badge);
      const liveRates = resolveWorldCardRates(world, snapshot?.servers);
      const ratesLine = node(
        "small",
        `EXP ${formatWorldRateRange(liveRates.expMin, liveRates.expMax, language)} · Drop ${formatWorldRateRange(liveRates.dropMin, liveRates.dropMax, language)} · Zen ${formatWorldRateRange(liveRates.zenMin, liveRates.zenMax, language)} · ${language === "vi" ? world.eventPresetVi : world.eventPresetEn}`,
      );
      const buttons = node("div", "", "world-servers");
      for (const srv of world.servers) {
        const srvRealm = snapshot?.servers.find((s) => s.id === srv.id && (s.season ?? "s6") === (world.season ?? "s6"));
        const btn = document.createElement("button");
        btn.type = "button";
        const vipTag = srvRealm?.vipOnly ? ` 🔒 ${t("vipOnlyBadge")}` : "";
        btn.textContent = `${t("server")} ${serverNumber(srv.id)} (${srv.players}/${srv.capacity})${vipTag}`;
        btn.setAttribute("aria-current", String(String(srv.id) === selected && (world.season ?? "s6") === selectedRealmSeason));
        btn.addEventListener("click", () => {
          const previousSeason = activeSeason();
          selected = String(srv.id);
          selectedRealmSeason = parseLaunchSeason(world.season) ?? "s6";
          render();
          if (activeSeason() !== previousSeason) refreshSeasonFeeds();
          else if (details) renderDetails();
        });
        buttons.append(btn);
      }
      card.append(header, ratesLine, buttons);
      worldsContainer.append(card);
    }
  } else {
    for (const realm of snapshot?.servers ?? []) {
      const option = new Option(`${t("all")} ${serverNumber(realm.id)}`, serverKey(realm.season, realm.id));
      option.dataset.program = realm.program ?? "";
      select.add(option);
    }
  }
  const holds = (w: WorldGroup) => w.servers.some((s) => String(s.id) === selected);
  const matchedWorld = worlds.find((w) => holds(w) && (w.season ?? "s6") === activeSeason()) ?? worlds.find(holds);
  select.value = serverKey(matchedWorld?.season ?? current()?.season, selected);
  renderHeroSeason(matchedWorld);
  if (matchedWorld && !matchedWorld.isOpen) {
    element("notice").textContent = t("worldLockedNotice").replace("%s", matchedWorld.openingDateSydney || matchedWorld.openingDateUtc || "");
  }
  const realm = current();
  if (!realm) {
    for (const id of ["stats", "event-list", "classes", "maps"]) empty(id);
    element("updated").textContent = "";
    return;
  }
  renderStats(realm);
  renderEvents(realm);
  renderMaps();
  const classes = clear("classes");
  for (const entry of realm.classes) {
    const row = node("div", "");
    row.append(
      node("span", localized(entry.name)),
      node("small", `${t("required")} ${entry.requiredLevel}`),
    );
    classes.append(row);
  }
  if (!realm.classes.length) empty("classes");
  element("updated").textContent =
    `${t("updated")}: ${new Date(snapshot!.updatedAt).toLocaleString(language, { timeZone: getHostTimeZone() })} · Sydney`;
}
async function refreshItemHistoryLink(): Promise<void> {
  const link = document.getElementById("home-item-history");
  if (!link) return;

  try {
    const response = await fetch(seasonUrl("/website/tracker/status"), {
      cache: "no-store",
      signal: AbortSignal.timeout(8000),
    });
    const status = response.ok ? await response.json() as { enabled?: boolean } | null : null;
    link.hidden = status?.enabled !== true;
  } catch {
    link.hidden = true;
  }
}

/** The percent of the host's data move while every game is closed for it, or null (see net/realmDiscovery.ts). */
let movingData: number | null = null;
async function readMovingData(): Promise<number | null> {
  try {
    const response = await fetch("/data/seasons.json", { cache: "no-store", signal: AbortSignal.timeout(4000) });
    return response.ok ? parseMovingData(await response.json()) : null;
  } catch {
    return null;
  }
}

async function refreshHighlightsAllLink(): Promise<void> {
  const link = document.getElementById("social-highlights-all");
  if (!link) return;

  try {
    const response = await fetch(seasonUrl("/website/public-item-trail?limit=1"), {
      cache: "no-store",
      signal: AbortSignal.timeout(8000),
    });
    const payload = response.ok ? await response.json() as { enabled?: boolean } | null : null;
    link.hidden = payload?.enabled !== true;
  } catch {
    link.hidden = true;
  }
}

async function refresh(): Promise<void> {
  const itemHistoryStatus = refreshItemHistoryLink();
  void refreshHighlightsAllLink();
  (element("refresh") as HTMLButtonElement).disabled = true;
  element("connection").textContent = t("loading");
  const previousSelected = selected;
  try {
    const response = await fetch("/website/data", {
      cache: "no-store",
      signal: AbortSignal.timeout(8000),
    });
    if (!response.ok) throw new Error("Server unavailable");
    const data: unknown = await response.json();
    if (
      typeof data !== "object" ||
      data === null ||
      !("servers" in data) ||
      !Array.isArray(data.servers) ||
      !("updatedAt" in data) ||
      typeof data.updatedAt !== "string"
    )
      throw new Error("Invalid snapshot");
    const merged = data as Snapshot;
    const baseServers = merged.servers.map((srv) => ({ ...srv, season: srv.season ?? "s6" as const }));
    const mergedWorlds = [...(merged.worlds ?? [])];
    const extraServers: Realm[] = [];
    try {
      const seasonsRes = await fetch("/data/seasons.json", { cache: "no-store", signal: AbortSignal.timeout(4000) });
      const seasonsJson = seasonsRes.ok ? (await seasonsRes.json()) as { connect?: Record<string, number | boolean | null> } : null;
      const fetches: Promise<void>[] = [];
      for (const extraKey of ["s9", "arena", "classic"] as const) {
        // The first season of this host is the base; one Season 9 world inside Season 6.3 isn't.
        if (baseServers.length > 0 && baseServers.every((srv) => srv.season === extraKey)) continue;
        if (typeof seasonsJson?.connect?.[extraKey] === "number") {
          fetches.push((async () => {
            try {
              const extraRes = await fetch(`/website/data/${extraKey}`, { cache: "no-store", signal: AbortSignal.timeout(6000) });
              if (!extraRes.ok) return;
              const extra = (await extraRes.json()) as Snapshot;
              if (Array.isArray(extra?.servers)) {
                for (const s of extra.servers) extraServers.push({ ...s, season: extraKey, program: extraKey });
              }
              if (Array.isArray(extra?.worlds)) {
                for (const w of extra.worlds) {
                  if (!mergedWorlds.some((existing) => existing.worldId === w.worldId && (existing.season ?? "s6") === extraKey)) {
                    mergedWorlds.push({ ...w, season: extraKey, program: extraKey });
                  }
                }
              }
            } catch { /* secondary realm offline or starting */ }
          })());
        }
      }
      await Promise.all(fetches);
    } catch { /* seasons.json optional */ }
    snapshot = { ...merged, worlds: mergedWorlds, servers: [...baseServers, ...extraServers] };
    if (!snapshot.servers.some((server) => String(server.id) === selected))
      selected = String(snapshot.servers[0]?.id ?? "");
  } catch {
    snapshot = null;
  } // Clear old numbers rather than present them as live.
  movingData = await readMovingData();
  render();
  if (selected !== previousSelected && details) renderDetails();
  await itemHistoryStatus;
  (element("refresh") as HTMLButtonElement).disabled = false;
}
for (const lang of ["en", "vi"] as const)
  element(lang).addEventListener("click", () => {
    language = lang;
    try {
      localStorage.setItem("website-language", lang);
      localStorage.setItem("hnmo.language", lang);
    } catch {
      /* Optional storage. */
    }
    render();
  });
element("server").addEventListener("change", (event) => {
  const [season, id] = (event.target as HTMLSelectElement).value.split(":");
  const previousSeason = activeSeason();
  selected = id ?? "";
  selectedRealmSeason = parseLaunchSeason(season) ?? "s6";
  render();
  if (activeSeason() !== previousSeason) refreshSeasonFeeds();
});
element("search").addEventListener("input", renderMaps);
element("refresh").addEventListener("click", () => void refresh());
render();
void loadGameName();
void refresh();
setInterval(() => {
  if (!document.hidden) void refresh();
}, REFRESH_MS);



// ---------- the game loads in the background ----------
// While the website is open, the browser fetches the game's code and its first, largest data files
// into its cache, so that "Enter the game" starts quickly. Low priority, after the page is idle.
function preloadGame(): void {
  const prefetch = (href: string, as: string) => {
    const link = document.createElement("link");
    link.rel = as === "script" ? "modulepreload" : "prefetch";
    link.href = href;
    if (as !== "script") link.as = as;
    document.head.append(link);
  };
  void fetch("/index.html", { cache: "force-cache" })
    .then((response) => (response.ok ? response.text() : ""))
    .then((page) => {
      const entry = /<script[^>]+type="module"[^>]+src="([^"]+)"/.exec(page)?.[1] ?? /src="(\/js\/main[^"]*\.js)"/.exec(page)?.[1];
      if (entry) prefetch(entry, "script");
      for (const file of ["/data/Player/player.bmd", "/data/Monsters/Monsters.json", "/data/Monsters/Models.json"]) prefetch(file, "fetch");
    })
    .catch(() => undefined);
}
const idle = (window as unknown as { requestIdleCallback?: (callback: () => void) => void }).requestIdleCallback;
if (idle) idle(preloadGame);
else setTimeout(preloadGame, 1500);

// ---------- schedule, rankings and drops (read from the server, /website/details) ----------

interface RankedCharacter { rank: number; name: string | null; className: string; level: number; masterLevel: number; resets: number }
interface EventRanking { type: string; entries: { rank: number; name: string | null; className: string; score: number; games: number }[] }
interface UpcomingEvent { name: string; nameVi: string; startsAt: string }
interface DropGroup { name: string | null; chancePercent: number; minimumMonsterLevel: number | null; maximumMonsterLevel: number | null; monster: string | null; itemCount: number }
interface HallOfFameEntry { month: string; name: string | null; className: string; level: number; masterLevel: number; resets: number; wins: number; inProgress?: boolean }
type BannedCharacterEntry = string | { name: string; reasonEn?: string | null; reasonVi?: string | null; expiresAtUtc?: string | null };
interface Details {
  shown?: boolean;
  characters: RankedCharacter[] | null;
  eventRankings: EventRanking[] | null;
  hallOfFame?: HallOfFameEntry[] | null;
  bannedCharacters?: BannedCharacterEntry[] | null;
  upcoming: { serverId: number; events: UpcomingEvent[] }[] | null;
  drops: DropGroup[] | null;
}
let details: Details | null = null;
let showAllDrops = false;
let eventType = "";
const EVENT_NAMES: Record<string, [string, string]> = {
  BloodCastle: ["Blood Castle", "Huyết Lâu"],
  DevilSquare: ["Devil Square", "Quảng Trường Quỷ"],
  ChaosCastle: ["Chaos Castle", "Hỗn Nguyên Lâu"],
  IllusionTemple: ["Illusion Temple", "Đền Ảo Ảnh"],
};

function table(id: string, headers: [string, boolean][], rows: (string | number)[][], emptyText: string): void {
  const target = clear(id);
  const wrap = target.parentElement;
  wrap?.querySelectorAll(".table-more").forEach((btn) => btn.remove());
  if (!rows.length) {
    const row = document.createElement("tr");
    const cell = node("td", emptyText, "muted") as HTMLTableCellElement;
    cell.colSpan = Math.max(1, headers.length);
    row.append(cell);
    target.append(row);
    return;
  }
  const head = document.createElement("tr");
  for (const [label, numeric] of headers) head.append(node("th", label, numeric ? "num" : ""));
  target.append(head);
  const extraRows: HTMLTableRowElement[] = [];
  const limitRows = id !== "drop-table";
  const expanded = expandedTables.has(id);
  rows.forEach((values, rowIndex) => {
    const row = document.createElement("tr");
    values.forEach((value, index) => {
      const td = node("td", String(value), index === 0 ? "rank" : headers[index]?.[1] ? "num" : "");
      if (headers[index]?.[0] && String(value).trim().length > 0) td.dataset.label = headers[index][0];
      row.append(td);
    });
    if (limitRows && rowIndex >= PREVIEW_ROWS) {
      row.hidden = !expanded;
      extraRows.push(row);
    }
    target.append(row);
  });
  if (limitRows && extraRows.length > 0 && wrap) {
    const btn = node("button", t(expanded ? "showLess" : "showMore"), "secondary table-more") as HTMLButtonElement;
    btn.type = "button";
    btn.addEventListener("click", () => {
      const next = !expandedTables.has(id);
      if (next) expandedTables.add(id); else expandedTables.delete(id);
      for (const r of extraRows) r.hidden = !next;
      btn.textContent = t(next ? "showLess" : "showMore");
    });
    wrap.append(btn);
  }
}

function renderUpcomingEvent(event: UpcomingEvent): HTMLElement {
  const slot = node("div", "", "slot");
  const times = websiteEventTime(event.startsAt, language);
  if (!times) { slot.append(node("p", t("partUnavailable"), "muted")); return slot; }
  const time = node("time", fill(t("eventTimes"), times.sydney, times.visitor));
  time.setAttribute("datetime", event.startsAt);
  slot.append(time, node("span", language === "vi" ? event.nameVi : event.name));
  return slot;
}

function renderDetails(): void {
  if (details) showPart("rankings", isPartShown(details));
  element("details-notice").textContent = details ? "" : t("detailsOffline");
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  element("timezone").textContent = `${t("yourTime")}: ${zone}`;
  // Schedule of the chosen server.
  const upcomingTarget = clear("upcoming");
  const events = details?.upcoming?.find((entry) => String(entry.serverId) === selected)?.events ?? (details?.upcoming ? [] : null);
  if (events === null) upcomingTarget.append(node("p", details ? t("partUnavailable") : "", "muted"));
  else if (!events.length) upcomingTarget.append(node("p", t("noUpcoming"), "muted"));
  for (const event of events ?? []) upcomingTarget.append(renderUpcomingEvent(event));
  // Character ranking.
  const characters = details?.characters;
  const hideMasterDetails = shouldHideMasterForSeason(activeSeason());
  if (characters === null || characters === undefined) table("ranking", [], [], details ? t("partUnavailable") : "");
  else if (hideMasterDetails) {
    table("ranking", [[t("rank"), false], [t("character"), false], [t("className"), false], [t("level"), true], [t("resets"), true]],
      characters.map((c) => [c.rank, c.name ?? "—", localized(c.className), c.level, c.resets]), t("noRanking"));
  } else {
    table("ranking", [[t("rank"), false], [t("character"), false], [t("className"), false], [t("level"), true], [t("masterShort"), true], [t("resets"), true]],
      characters.map((c) => [c.rank, c.name ?? "—", localized(c.className), c.level, c.masterLevel, c.resets]), t("noRanking"));
  }
  // Event rankings.
  const select = element("event-ranking") as HTMLSelectElement;
  const boards = details?.eventRankings ?? [];
  if (!boards.some((board) => board.type === eventType)) eventType = boards[0]?.type ?? "";
  select.replaceChildren(...boards.map((board) => new Option(EVENT_NAMES[board.type]?.[language === "vi" ? 1 : 0] ?? board.type, board.type)));
  select.value = eventType;
  const board = boards.find((entry) => entry.type === eventType);
  if (!details?.eventRankings) table("event-table", [], [], details ? t("partUnavailable") : "");
  else table("event-table", [[t("rank"), false], [t("character"), false], [t("className"), false], [t("score"), true], [t("games"), true]],
    (board?.entries ?? []).map((e) => [e.rank, e.name ?? "—", localized(e.className), e.score, e.games]), t("noRanking"));
  const hof = details?.hallOfFame;
  const hofMonth = (h: HallOfFameEntry) => h.inProgress ? `${h.month} (${t("inProgress")})` : h.month;
  if (!hof) table("hall-of-fame-table", [], [], details ? t("noRanking") : "");
  else if (hideMasterDetails) {
    table("hall-of-fame-table", [[t("month"), false], [t("character"), false], [t("className"), false], [t("level"), true], [t("resets"), true], [t("wins"), true]],
      hof.map((h) => [hofMonth(h), h.name ?? "—", localized(h.className), h.level, h.resets, h.wins]), t("noRanking"));
  } else {
    table("hall-of-fame-table", [[t("month"), false], [t("character"), false], [t("className"), false], [t("level"), true], [t("masterShort"), true], [t("resets"), true], [t("wins"), true]],
      hof.map((h) => [hofMonth(h), h.name ?? "—", localized(h.className), h.level, h.masterLevel, h.resets, h.wins]), t("noRanking"));
  }
  element("banned-characters").hidden = !details?.bannedCharacters;
  element("banned-characters-title").textContent = language === "vi" ? "Nhân vật đang bị khóa" : "Active character bans";
  const banEmptyText = language === "vi" ? "Chưa có bản ghi công khai." : "No public records.";
  const banRows = (details?.bannedCharacters ?? []).map((entry) => {
    if (typeof entry === "string") return [entry, "—", "—"];
    const reason = (language === "vi" ? entry.reasonVi : entry.reasonEn) || entry.reasonEn || entry.reasonVi || "—";
    let ends = t("banPermanent");
    if (entry.expiresAtUtc) {
      const parsed = new Date(entry.expiresAtUtc);
      ends = Number.isNaN(parsed.getTime()) ? entry.expiresAtUtc : parsed.toLocaleString(language === "vi" ? "vi-VN" : "en-AU", { dateStyle: "short", timeStyle: "short" });
    }
    return [entry.name, reason, ends];
  });
  table("banned-characters-table", [[t("character"), false], [t("banReason"), false], [t("banEnds"), false]], banRows, banEmptyText);
  // Drops.
  const drops = details?.drops;
  if (drops === null || drops === undefined) table("drop-table", [], [], details ? t("partUnavailable") : "");
  else table("drop-table", [[t("dropGroup"), false], [t("chance"), true], [t("monsterLevel"), false], [t("monster"), false], [t("items"), true]],
    (showAllDrops ? drops : drops.slice(0, PREVIEW_ROWS)).map((d) => [localized(d.name), `${d.chancePercent}%`,
      d.minimumMonsterLevel === null && d.maximumMonsterLevel === null ? "—" : `${d.minimumMonsterLevel ?? 0}–${d.maximumMonsterLevel ?? "∞"}`,
      d.monster ? localized(d.monster) : t("anyMonster"), d.itemCount]), t("noRanking"));
  const more = element("drops-more");
  more.hidden = !drops || drops.length <= PREVIEW_ROWS;
  more.textContent = t(showAllDrops ? "showLess" : "showMore");
}

async function refreshDetails(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/details"), { cache: "no-store", signal: AbortSignal.timeout(12000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as Details;
    if (typeof data !== "object" || data === null) throw new Error("Invalid details");
    details = data;
  } catch {
    details = null; // never show old rankings as current
  }
  renderDetails();
}

element("drops-more").addEventListener("click", () => {
  showAllDrops = !showAllDrops;
  renderDetails();
});
element("event-ranking").addEventListener("change", (event) => {
  eventType = (event.target as HTMLSelectElement).value;
  renderDetails();
});
for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderDetails());
element("server").addEventListener("change", () => renderDetails());
element("refresh").addEventListener("click", () => void refreshDetails());
void refreshDetails();
seasonFeedRefreshers.push(() => { void refreshDetails(); });
setInterval(() => {
  if (!document.hidden) void refreshDetails();
}, 60000);

// ---------- missions (read from the server, /website/missions) ----------

interface PublicReward { zen: number; coins: number; coinType: string; items: { group: number; number: number; level: number; count: number; name?: string | null }[] }
interface PublicMission { id: string; period: "daily" | "weekly"; kind: string; titleEn: string; titleVi: string; target: number; reward: PublicReward }
interface PublicMissions { missions: PublicMission[]; nextDaily?: number; streak?: { bonusDay: number; bonus: PublicReward }; earnedDailyCap?: number }
let missions: PublicMissions | null = null;


function rewardLine(reward: PublicReward): string {
  const parts: string[] = [];
  const format = (value: number) => value.toLocaleString(language === "vi" ? "vi-VN" : "en-AU");
  if (reward.zen > 0) parts.push(`${format(reward.zen)} Zen`);
  if (reward.coins > 0) parts.push(`${format(reward.coins)} ${coinName(reward.coinType)}`);
  for (const item of reward.items) parts.push(`${item.name ? localized(item.name) : `${item.group}/${item.number}`}${item.level > 0 ? ` +${item.level}` : ""} x${item.count}`);
  return parts.join(" · ");
}

function renderMissions(): void {
  element("missions-notice").textContent = missions ? "" : t("missionsOffline");
  for (const period of ["daily", "weekly"] as const) {
    const target = clear(`missions-${period}`);
    const list = missions?.missions.filter((mission) => mission.period === period) ?? [];
    if (missions && !list.length) target.append(node("p", t("missionsNone"), "muted"));
    for (const mission of list) {
      const card = node("article", "", "mission");
      card.dataset.mission = mission.id;
      const reward = rewardLine(mission.reward);
      card.append(node("h4", (language === "vi" ? mission.titleVi : mission.titleEn) || mission.titleEn));
      if (reward) card.append(node("p", `${t("missionsReward")}: ${reward}`));
      target.append(card);
    }
  }
  const minutes = missions?.nextDaily ? Math.max(0, Math.ceil((missions.nextDaily - Date.now()) / 60000)) : null;
  element("missions-reset").textContent = minutes === null ? "" : `${t("missionsReset")} ${Math.floor(minutes / 60)} ${language === "vi" ? "giờ" : "h"} ${minutes % 60} ${language === "vi" ? "phút" : "min"}`;
  const extra: string[] = [];
  if (missions?.streak) extra.push(t("missionsStreak").replace("%d", String(missions.streak.bonusDay)).replace("%s", rewardLine(missions.streak.bonus)));
  if (missions?.earnedDailyCap) extra.push(t("missionsCap").replace("%d", String(missions.earnedDailyCap)));
  element("missions-extra").textContent = extra.join(" ");
}

async function refreshMissions(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/missions"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicMissions;
    if (typeof data !== "object" || data === null || !Array.isArray(data.missions)) throw new Error("Invalid missions");
    missions = data;
  } catch {
    missions = null;
  }
  renderMissions();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderMissions());
element("refresh").addEventListener("click", () => void refreshMissions());
void refreshMissions();
seasonFeedRefreshers.push(() => { void refreshMissions(); });
setInterval(() => {
  if (!document.hidden) void refreshMissions();
}, 5 * 60000);

// ---------- new players (read from the server, /website/onboarding) ----------

interface PublicKitItem { group: number; number: number; level: number; count: number; durability: number; skill: boolean; luck: boolean; optionLevel: number; excellent: number; classNumber: number; className?: string | null; name?: string | null }
interface PublicStep { id: string; kind: string; titleEn: string; titleVi: string; hintEn: string; hintVi: string; target: number; optional: boolean; reward: PublicReward }
interface PublicOnboarding {
  enabled: boolean; guideEnabled?: boolean; newCharacterMaxLevel?: number; giftsPerAccount?: boolean; steps?: PublicStep[] | null; final?: PublicReward | null;
  kit?: { perAccount: boolean; moneyPerAccount?: boolean; zen: number; coins: number; coinType: string; points: number; buffMinutes: number; buffName?: string | null; items: PublicKitItem[] } | null;
}
let onboarding: PublicOnboarding | null = null;

function kitItemLine(item: PublicKitItem): string {
  const extras: string[] = [];
  if (item.skill) extras.push(t("newSkill"));
  if (item.luck) extras.push(t("newLuck"));
  if (item.optionLevel > 0) extras.push(`+${item.optionLevel * 4}`);
  if (item.group === 14 && item.durability > 1) extras.push(t("newStack").replace("%d", String(item.durability)));
  const name = item.name ? localized(item.name) : `${item.group}/${item.number}`;
  return `${name}${item.level > 0 ? ` +${item.level}` : ""}${item.count > 1 ? ` x${item.count}` : ""}${extras.length ? ` (${extras.join(", ")})` : ""}`;
}

function renderOnboarding(): void {
  const notice = element("newplayers-notice");
  const kitTarget = clear("newplayers-kit");
  const stepsTarget = clear("newplayers-steps");
  element("newplayers-extra").textContent = "";
  if (!onboarding) { notice.textContent = t("newOffline"); return; }
  if (!onboarding.enabled || (!onboarding.kit && !onboarding.steps)) { notice.textContent = t("newOff"); return; }
  notice.textContent = "";
  const kit = onboarding.kit;
  if (kit) {
    const card = node("article", "", "mission newplayers-kit");
    card.append(node("h4", t("newKit")));
    card.append(node("p", kit.perAccount ? t("newKitPerAccount") : t("newKitPerCharacter")));
    const groups = new Map<string, PublicKitItem[]>();
    for (const item of kit.items) {
      const key = item.classNumber < 0 ? t("newKitAll") : localized(item.className ?? `#${item.classNumber}`);
      groups.set(key, [...(groups.get(key) ?? []), item]);
    }
    for (const [label, items] of groups) {
      const line = node("p", `${label}: ${items.map(kitItemLine).join(" · ")}`);
      line.dataset.kitClass = label;
      card.append(line);
    }
    const extra = rewardLine({ zen: kit.zen, coins: kit.coins, coinType: kit.coinType, items: [] });
    if (extra) card.append(node("p", kit.moneyPerAccount ? t("newKitMoneyPerAccount").replace("%s", extra) : extra));
    if (kit.points > 0) card.append(node("p", t("newKitPoints").replace("%d", String(kit.points))));
    if (kit.buffMinutes > 0) {
      card.append(node("p", kit.buffName
        ? t("newKitBuff").replace("%s", localized(kit.buffName)).replace("%d", String(kit.buffMinutes))
        : t("newKitBuffPlain").replace("%d", String(kit.buffMinutes))));
    }
    kitTarget.append(card);
  }
  const steps = onboarding.steps ?? [];
  element("newplayers-steps-head").hidden = steps.length === 0;
  steps.forEach((step, index) => {
    const card = node("article", "", "mission");
    card.dataset.step = step.id;
    card.append(node("h4", `${index + 1}. ${(language === "vi" ? step.titleVi : step.titleEn) || step.titleEn}${step.optional ? ` (${t("newOptional")})` : ""}`));
    const hint = (language === "vi" ? step.hintVi : step.hintEn) || step.hintEn;
    if (hint) card.append(node("p", hint));
    const reward = rewardLine(step.reward);
    if (reward) card.append(node("p", `${t("missionsReward")}: ${reward}`));
    stepsTarget.append(card);
  });
  const extra: string[] = [];
  const final = onboarding.final ? rewardLine(onboarding.final) : "";
  if (steps.length && final) extra.push(`${t("newFinal")}: ${final}.`);
  if (steps.length && onboarding.giftsPerAccount) extra.push(t("newGiftsPerAccount"));
  if (onboarding.newCharacterMaxLevel) extra.push(t("newLevel").replace("%d", String(onboarding.newCharacterMaxLevel)));
  element("newplayers-extra").textContent = extra.join(" ");
}

async function refreshOnboarding(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/onboarding"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicOnboarding;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid onboarding");
    onboarding = data;
  } catch {
    onboarding = null;
  }
  renderOnboarding();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderOnboarding());
element("refresh").addEventListener("click", () => void refreshOnboarding());
void refreshOnboarding();
seasonFeedRefreshers.push(() => { void refreshOnboarding(); });
setInterval(() => {
  if (!document.hidden) void refreshOnboarding();
}, 5 * 60000);

// ---------- world bosses (read from the server, /website/world-bosses) ----------

interface BossTop { rank: number; name: string; damage: number; share: number }
interface BossKill { bossId: string; nameEn: string; nameVi: string; endedAt: number; killed: boolean; lastHit?: string | null; fighters: number; top: BossTop[] }
interface PublicBoss {
  id: string; nameEn: string; nameVi: string; map: number; mapName?: string | null; schedule: "every" | "fixed"; everyHours: number;
  times: string; days: string[]; nextSpawn?: number | null; despawnMinutes: number;
  alive?: { x: number; y: number; spawnedAt: number; despawnAt: number; fighters: number } | null;
  rewards: { top1: PublicReward; top2: PublicReward; top3: PublicReward; top10: PublicReward; participation: PublicReward; lastHit: PublicReward; participationMinimumPercent: number };
  lastKill?: BossKill | null;
}
interface RankLine { rank: number; name: string; points: number; coins?: number; coinType?: string }
interface PublicBosses {
  off?: boolean; now: number; bosses: PublicBoss[];
  announcements?: { at: number; phase: string; textEn: string; textVi: string }[];
  week?: { ends: number; rankings: Record<string, RankLine[]>; castleSiegeGuild?: string | null };
  prizes?: Record<string, { enabled: boolean; coinType: string; ranks: { rank: number; coins: number }[] }>;
  castleSiege?: { enabled: boolean; coinType: string; coinsPerMember: number };
  lastWeek?: { week: string; winners: Record<string, RankLine[]>; castleSiegeGuild?: string | null } | null;
}
let bosses: PublicBosses | null = null;
let bossesSkew = 0;
const RANKING_KEYS: [string, CopyKey][] = [["BossHunt", "bossesRankBossHunt"], ["BloodCastle", "bossesRankBloodCastle"], ["DevilSquare", "bossesRankDevilSquare"], ["ChaosCastle", "bossesRankChaosCastle"]];

function bossName(boss: { nameEn: string; nameVi: string }): string {
  return (language === "vi" ? boss.nameVi : boss.nameEn) || boss.nameEn;
}

/** "Sat 20:00" in Sydney or the visitor's own time zone. */
function bossClock(at: number, timeZone?: string): string {
  return new Intl.DateTimeFormat(language === "vi" ? "vi-VN" : "en-AU", { weekday: "short", day: "numeric", month: "short", hour: "2-digit", minute: "2-digit", hour12: false, ...(timeZone ? { timeZone } : {}) }).format(at);
}

function bossCountdown(at: number): string {
  const seconds = Math.max(0, Math.round((at - (Date.now() + bossesSkew)) / 1000));
  const hours = Math.floor(seconds / 3600);
  const minutes = Math.floor((seconds % 3600) / 60);
  return hours > 0 ? `${hours} ${language === "vi" ? "giờ" : "h"} ${String(minutes).padStart(2, "0")} ${language === "vi" ? "phút" : "min"}` : `${minutes}:${String(seconds % 60).padStart(2, "0")}`;
}

function dayName(day: string): string {
  const index = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"].indexOf(day);
  if (index < 0) return day;
  // 2026-11-15 was a Sunday.
  return new Intl.DateTimeFormat(language === "vi" ? "vi-VN" : "en-AU", { weekday: "short", timeZone: "UTC" }).format(Date.UTC(2026, 10, 15 + index));
}

function rankList(lines: RankLine[], withCoins: boolean): HTMLElement {
  const list = document.createElement("ol");
  if (!lines.length) return node("p", t("bossesNoEntries"), "muted");
  const format = (value: number) => value.toLocaleString(language === "vi" ? "vi-VN" : "en-AU");
  for (const line of lines) {
    const coins = withCoins && line.coins ? ` · ${format(line.coins)} ${coinName(line.coinType ?? "GoblinPoints")}` : "";
    list.append(node("li", `${line.name} — ${format(line.points)} ${t("bossesPoints").toLowerCase()}${coins}`));
  }
  return list;
}

function renderBosses(): void {
  const data = bosses;
  element("bosses-notice").textContent = data ? (data.off ? t("bossesOff") : "") : t("bossesOffline");
  const list = clear("bosses-list");
  if (data && !data.off && !data.bosses.length) list.append(node("p", t("bossesNone"), "muted"));
  const format = (value: number) => value.toLocaleString(language === "vi" ? "vi-VN" : "en-AU");
  for (const boss of data?.bosses ?? []) {
    const card = node("article", "", boss.alive ? "boss alive" : "boss");
    card.dataset.boss = boss.id;
    card.append(node("h4", bossName(boss)));
    card.append(node("p", `${t("bossesMap")}: ${boss.mapName ? localized(boss.mapName) : boss.map}`));
    if (boss.alive) {
      card.append(node("p", `${t("bossesAlive")} ${bossCountdown(boss.alive.despawnAt)} (${boss.alive.x}, ${boss.alive.y})`, "boss-when"));
    } else if (boss.nextSpawn) {
      const when = node("p", `${t("bossesNext")}: ${bossClock(boss.nextSpawn, getHostTimeZone())} (Sydney) · ${t("bossesIn")} ${bossCountdown(boss.nextSpawn)}`, "boss-when");
      when.dataset.next = String(boss.nextSpawn);
      card.append(when);
      card.append(node("p", `${t("bossesYourTime")}: ${bossClock(boss.nextSpawn)}`));
    }
    const schedule = boss.schedule === "every" ? `${t("bossesEvery").replace("%d", String(boss.everyHours))} ${boss.times.split(",")[0]}` : `${t(boss.days.length ? "bossesAt" : "bossesTimes")} ${boss.times}`;
    card.append(node("p", boss.days.length ? `${schedule} · ${t("bossesDays")} ${boss.days.map(dayName).join(", ")}` : schedule));
    const rewards = document.createElement("ul");
    const tiers: [CopyKey, PublicReward][] = [["bossesRewardTop1", boss.rewards.top1], ["bossesRewardTop2", boss.rewards.top2], ["bossesRewardTop3", boss.rewards.top3], ["bossesRewardTop10", boss.rewards.top10], ["bossesRewardParticipation", boss.rewards.participation], ["bossesRewardLastHit", boss.rewards.lastHit]];
    for (const [key, reward] of tiers) {
      const line = rewardLine(reward);
      if (line) rewards.append(node("li", `${t(key).replace("%s", String(boss.rewards.participationMinimumPercent))}: ${line}`));
    }
    card.append(rewards);
    const kill = boss.lastKill;
    if (kill) {
      const head = kill.killed
        ? `${t("bossesLastKill")}: ${bossClock(kill.endedAt, getHostTimeZone())} (Sydney)${kill.lastHit ? ` · ${t("bossesLastHit")}: ${kill.lastHit}` : ""}`
        : `${t("bossesLastKill")}: ${bossClock(kill.endedAt, getHostTimeZone())} (Sydney) · ${t("bossesLeft")}`;
      card.append(node("p", head));
      const top = document.createElement("ol");
      top.className = "boss-top";
      for (const line of kill.top) top.append(node("li", `${line.name} — ${format(line.damage)} (${line.share}%)`));
      if (kill.top.length) card.append(top);
    }
    list.append(card);
  }

  const news = clear("bosses-news");
  for (const item of data?.announcements ?? []) news.append(node("li", `${bossClock(item.at, getHostTimeZone())} — ${(language === "vi" ? item.textVi : item.textEn) || item.textEn}`));

  element("bosses-week-ends").textContent = data?.week ? `${t("bossesWeekEnds")} ${bossCountdown(data.week.ends)}` : "";
  for (const [target, rankings, withCoins] of [["bosses-week", data?.week?.rankings, false], ["bosses-last-week", data?.lastWeek?.winners, true]] as const) {
    const box = clear(target);
    if (!data || data.off) continue;
    for (const [key, label] of RANKING_KEYS) {
      const prize = data.prizes?.[key];
      if (prize && !prize.enabled && !withCoins) continue;
      const column = node("div", "", "boss-ranking");
      column.dataset.ranking = key;
      column.append(node("h4", t(label)));
      column.append(rankList(rankings?.[key] ?? [], withCoins));
      if (!withCoins && prize?.enabled && prize.ranks.length) {
        column.append(node("p", `${t("bossesPrizes")}: ${prize.ranks.map((r) => `${r.rank}. ${format(r.coins)}`).join(", ")} ${coinName(prize.coinType)}`, "muted"));
      }
      box.append(column);
    }
  }
  const siege: string[] = [];
  if (data?.castleSiege?.enabled) siege.push(`${t("bossesCastleSiege")}: ${t("bossesCastleSiegeText").replace("%d", format(data.castleSiege.coinsPerMember))}`);
  if (data?.week?.castleSiegeGuild) siege.push(`${t("bossesWeek")}: ${data.week.castleSiegeGuild}`);
  if (data?.lastWeek?.castleSiegeGuild) siege.push(`${t("bossesLastWeek")}: ${data.lastWeek.castleSiegeGuild}`);
  element("bosses-siege").textContent = siege.join(" · ");
}

async function refreshBosses(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/world-bosses"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicBosses;
    if (typeof data !== "object" || data === null || !Array.isArray(data.bosses)) throw new Error("Invalid world bosses");
    bosses = data;
    bossesSkew = typeof data.now === "number" ? data.now - Date.now() : 0;
  } catch {
    bosses = null;
  }
  renderBosses();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderBosses());
element("refresh").addEventListener("click", () => void refreshBosses());
void refreshBosses();
seasonFeedRefreshers.push(() => { void refreshBosses(); });
setInterval(() => {
  if (!document.hidden) void refreshBosses();
}, 60000);
// The countdowns.
setInterval(() => {
  if (!document.hidden && bosses) renderBosses();
}, 1000);

// ---------- guilds (read from the server, /website/guilds) ----------

interface GuildBonus { level: number; xp: number; exp: number; zen: number; defense: number }
interface PublicGuilds {
  enabled: boolean; shown?: boolean; now?: number; weekEnds?: number; dailyCap?: number; buffsEnabled?: boolean; buffNameEn?: string; buffNameVi?: string;
  levels?: GuildBonus[]; sources?: { source: string; xp: number }[]; onlineMinutes?: number; siegeLadderBonus?: number;
  ladderOn?: boolean; ladderMinimumXp?: number;
  rewards?: { from: number; to: number; coins: number; masterBonus: number; coinType: string; zen: number; items: PublicReward["items"] }[];
  ladder?: { rank: number; name: string; xp: number; level: number; members?: number | null }[];
  lastWeek?: { week: string; lines: { rank: number; name: string; xp: number; coins: number; coinType: string; paid: number }[] } | null;
  guilds?: { name: string; level: number; xp: number; members?: number | null }[];
  sieges?: { at: number; name: string }[];
}
let guilds: PublicGuilds | null = null;

const GUILD_SOURCES: Record<string, Parameters<typeof t>[0]> = {
  MonsterKill: "guildsSourceMonsterKill", EventFinish: "guildsSourceEventFinish", EventWin: "guildsSourceEventWin",
  WorldBossKill: "guildsSourceWorldBossKill", WorldBossDamage: "guildsSourceWorldBossDamage", Mission: "guildsSourceMission",
  OnlineTime: "guildsSourceOnlineTime", CastleSiege: "guildsSourceCastleSiege",
};

function guildBonus(level: GuildBonus): string {
  const parts: string[] = [];
  if (level.exp > 0) parts.push(`+${level.exp}% ${t("guildsExp")}`);
  if (level.zen > 0) parts.push(`+${level.zen}% ${t("guildsZen")}`);
  if (level.defense > 0) parts.push(`+${level.defense} ${t("guildsDefense")}`);
  return parts.length ? parts.join(" · ") : t("guildsNoBuff");
}

function renderGuilds(): void {
  const format = (value: number) => value.toLocaleString(language === "vi" ? "vi-VN" : "en-AU");
  const data = guilds;
  const notice = element("guilds-notice");
  notice.textContent = !data ? t("guildsOffline") : !data.enabled ? t("guildsOff") : "";
  const on = !!data?.enabled;
  const members = (count?: number | null) => (count === null || count === undefined ? "—" : format(count));
  if (data) showPart("guilds", isPartShown(data));
  element("guilds-week-ends").textContent = on && data?.weekEnds ? `${t("guildsWeekEnds")} ${bossCountdown(data.weekEnds)}` : "";
  table("guilds-ladder", [["#", false], [t("guildsGuild"), false], [t("guildsLevel"), true], [t("guildsMembers"), true], [t("guildsPoints"), true]],
    on ? (data?.ladder ?? []).map((l) => [l.rank, l.name, l.level, members(l.members), format(l.xp)]) : [], on ? t("guildsNone") : "");
  const rewards = on && data?.ladderOn ? data.rewards ?? [] : [];
  element("guilds-rewards").textContent = rewards.length
    ? `${t("guildsRewards")}: ${rewards.map((r) => {
      const ranks = r.from === r.to ? `#${r.from}` : `#${r.from}–${r.to}`;
      const prize = rewardLine({ zen: r.zen, coins: r.coins, coinType: r.coinType, items: r.items });
      return `${ranks} ${prize}${r.masterBonus > 0 ? ` (${t("guildsMaster").replace("%d", format(r.masterBonus))})` : ""}`;
    }).join(" · ")}`
    : "";
  const last = on ? data?.lastWeek : null;
  element("guilds-last-week-of").textContent = last ? `${t("guildsWeekOf")} ${last.week}` : "";
  table("guilds-last-week", [["#", false], [t("guildsGuild"), false], [t("guildsPoints"), true], [t("guildsCoins"), true]],
    (last?.lines ?? []).map((l) => [l.rank, l.name, format(l.xp), l.coins > 0 ? `${format(l.coins)} ${coinName(l.coinType)}` : "—"]), on ? t("noRanking") : "");
  table("guilds-all", [["#", false], [t("guildsGuild"), false], [t("guildsLevel"), true], [t("guildsMembers"), true], [t("guildsXp"), true]],
    on ? (data?.guilds ?? []).map((g, index) => [index + 1, g.name, g.level, members(g.members), format(g.xp)]) : [], on ? t("guildsNone") : "");
  const sieges = clear("guilds-sieges");
  if (on) {
    for (const siege of data?.sieges ?? []) sieges.append(node("li", `${bossClock(siege.at, getHostTimeZone())} — ${siege.name}`));
    if (!data?.sieges?.length) sieges.append(node("li", t("guildsNoSieges"), "muted"));
  }
  table("guilds-levels", [[t("guildsLevel"), false], [t("guildsXp"), true], [t("guildsBuff"), false]],
    on ? (data?.levels ?? []).map((l) => [l.level, format(l.xp), data?.buffsEnabled === false ? t("guildsNoBuff") : guildBonus(l)]) : [], "");
  const sources = on ? (data?.sources ?? []).map((s) => {
    const label = GUILD_SOURCES[s.source] ? t(GUILD_SOURCES[s.source]).replace("%d", String(data?.onlineMinutes ?? 10)) : s.source;
    return `${label} +${format(s.xp)}`;
  }) : [];
  element("guilds-sources").textContent = sources.length
    ? `${t("guildsSources")}: ${sources.join(" · ")}${data?.dailyCap ? ` (${t("guildsCap").replace("%d", format(data.dailyCap))})` : ""}`
    : "";
}

async function refreshGuilds(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/guilds"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicGuilds;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid guilds");
    guilds = data;
  } catch {
    guilds = null;
  }
  renderGuilds();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderGuilds());
element("refresh").addEventListener("click", () => void refreshGuilds());
void refreshGuilds();
seasonFeedRefreshers.push(() => { void refreshGuilds(); });
setInterval(() => {
  if (!document.hidden) void refreshGuilds();
}, 5 * 60000);

// ---------- community (read from the server, /website/community) ----------

interface PublicCommunity {
  enabled: boolean; now?: number;
  discord?: { on: boolean; coins: number; coinType: string };
  zalo?: { on: boolean; coins: number; coinType: string };
  events?: { id: string; titleEn: string; titleVi: string; descriptionEn: string; descriptionVi: string; start?: number | null; end?: number | null; phase: string; hasCode: boolean; winners: string[]; reward: PublicReward }[];
  highlights?: { at: number; kind: string; textEn: string; textVi: string }[];
}
let community: PublicCommunity | null = null;

function renderCommunity(): void {
  const format = (value: number) => value.toLocaleString(language === "vi" ? "vi-VN" : "en-AU");
  const data = community;
  element("social-notice").textContent = !data ? t("communityOffline") : !data.enabled ? t("communityOff") : "";
  const on = !!data?.enabled;
  const coins = clear("social-coins");
  if (on && data?.discord?.on) coins.append(node("li", t("communityDiscordHow").replace("%s", `${format(data.discord.coins)} ${coinName(data.discord.coinType)}`)));
  if (on && data?.zalo?.on) coins.append(node("li", t("communityZaloHow").replace("%s", `${format(data.zalo.coins)} ${coinName(data.zalo.coinType)}`)));
  if (on && (data?.events ?? []).some((e) => e.hasCode)) coins.append(node("li", t("communityCodeHow")));
  const events = clear("social-events");
  for (const event of on ? data?.events ?? [] : []) {
    const box = node("div", "", "community-event");
    box.append(node("strong", (language === "vi" ? event.titleVi : event.titleEn) || event.titleEn || event.titleVi));
    const description = (language === "vi" ? event.descriptionVi : event.descriptionEn) || event.descriptionEn;
    if (description) box.append(node("p", description, "muted"));
    const span = event.phase === "Upcoming" && event.start ? `${t("communityUpcoming")} ${bossClock(event.start, getHostTimeZone())}`
      : event.phase === "Ended" ? t("communityEnded")
        : `${t("communityOpen")}${event.end ? ` ${t("communityUntil")} ${bossClock(event.end, getHostTimeZone())}` : ""}`;
    const reward = rewardLine(event.reward);
    box.append(node("p", [span, reward ? `${t("communityReward")}: ${reward}` : ""].filter((p) => p).join(" · ")));
    if (event.winners.length) box.append(node("p", `${t("communityWinnersHow")}: ${event.winners.join(", ")}`, "muted"));
    events.append(box);
  }
  if (on && !data?.events?.length) events.append(node("p", t("communityNoEvents"), "muted"));
  const highlights = clear("social-highlights");
  for (const item of on ? data?.highlights ?? [] : []) {
    highlights.append(node("li", `${bossClock(item.at, getHostTimeZone())} — ${(language === "vi" ? item.textVi : item.textEn) || item.textEn}`));
  }
  if (on && !data?.highlights?.length) highlights.append(node("li", t("communityNoHighlights"), "muted"));
}

async function refreshCommunity(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/community"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicCommunity;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid community");
    community = data;
  } catch {
    community = null;
  }
  renderCommunity();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderCommunity());
element("refresh").addEventListener("click", () => void refreshCommunity());
void refreshCommunity();
seasonFeedRefreshers.push(() => { void refreshCommunity(); });
setInterval(() => {
  if (!document.hidden) void refreshCommunity();
}, 2 * 60000);

// ---------- top races (read from the server, /website/top-races) ----------

type RaceKind = "ResetsGained" | "LevelsGained" | "LevelReached" | "BossHuntPoints" | "PkKills" | "EventWins" | "GuildPoints" | "MonsterKills" | "OnlineMinutes";
interface PublicRacePrize { from: number; to: number; coins: number; coinType: string; zen: number; items: PublicReward["items"] }
interface PublicRace { id: string; titleEn: string; titleVi: string; kind: RaceKind; event: string; scope: string; cls: number; period: string; minimum: number; prizes: PublicRacePrize[] }
interface PublicRaceLine { rank: number; name: string; value: number; cls: number }
interface PublicTopRaces {
  enabled: boolean; shown?: boolean; now?: number;
  races?: { race: PublicRace; start: number; end: number; tables: { cls: number; lines: PublicRaceLine[] }[] }[];
  upcoming?: { race: PublicRace; start: number; end: number }[];
  history?: { raceId: string; titleEn: string; titleVi: string; kind: RaceKind; periodKey: string; start: number; end: number; tables: { cls: number; lines: PublicRaceLine[] }[] }[];
}
let topRaces: PublicTopRaces | null = null;
let topRacesSkew = 0;

const RACE_CLASSES = ["racesClass0", "racesClass1", "racesClass2", "racesClass3", "racesClass4", "racesClass5", "racesClass6"] as const;

function raceTitle(race: { titleEn: string; titleVi: string }): string {
  return (language === "vi" ? race.titleVi : race.titleEn) || race.titleEn;
}

function raceClass(cls: number): string {
  if (activeSeason() === "classic" && cls > 3) return "";
  const key = RACE_CLASSES[cls];
  return key ? t(key) : "";
}

function raceValue(kind: RaceKind, value: number): string {
  const n = value.toLocaleString(language === "vi" ? "vi-VN" : "en-AU");
  if (kind === "LevelReached") return language === "vi" ? `cấp ${n}` : `level ${n}`;
  return n;
}

function raceAbout(race: PublicRace): string {
  const period = race.period === "Daily" ? t("racesDaily") : race.period === "Weekly" ? t("racesWeekly") : race.period === "Monthly" ? t("racesMonthly") : t("racesCustom");
  const scope = race.kind === "GuildPoints" ? t("racesGuilds") : race.scope === "OneClass" ? t("racesOnly").replace("%s", raceClass(race.cls)) : race.scope === "PerClass" ? t("racesPerClass") : t("racesAll");
  return `${t(`racesKind${race.kind}` as CopyKey)} · ${period} · ${scope}`;
}

function raceCountdown(at: number): string {
  const minutes = Math.max(0, Math.ceil((at - (Date.now() + topRacesSkew)) / 60000));
  const days = Math.floor(minutes / 1440);
  const hours = Math.floor((minutes % 1440) / 60);
  return language === "vi"
    ? (days > 0 ? `${days} ngày ${hours} giờ` : `${hours} giờ ${String(minutes % 60).padStart(2, "0")} phút`)
    : (days > 0 ? `${days} d ${hours} h` : `${hours} h ${String(minutes % 60).padStart(2, "0")} min`);
}

const expandedRaces = new Set<string>();
function raceTable(raceKey: string, kind: RaceKind, lines: PublicRaceLine[]): HTMLElement {
  if (lines.length === 0) return node("p", t("racesNobody"), "muted");
  const table = document.createElement("table");
  table.className = "table";
  const head = document.createElement("tr");
  const labels = ["#", t("racesPlayer"), t("racesValue")];
  for (const label of labels) head.append(node("th", label));
  table.append(head);
  let expanded = expandedRaces.has(raceKey);
  const extraRows: HTMLTableRowElement[] = [];
  lines.forEach((line, rowIndex) => {
    const row = document.createElement("tr");
    [String(line.rank), line.name, raceValue(kind, line.value)].forEach((val, colIndex) => {
      const td = node("td", val);
      if (labels[colIndex]) td.dataset.label = labels[colIndex];
      row.append(td);
    });
    if (rowIndex >= PREVIEW_ROWS) {
      row.hidden = !expanded;
      extraRows.push(row);
    }
    table.append(row);
  });
  const wrap = node("div", "", "table-wrap");
  wrap.append(table);
  if (extraRows.length > 0) {
    const label = () => t(expanded ? "showLess" : "showMore");
    const btn = node("button", label(), "secondary table-more") as HTMLButtonElement;
    btn.type = "button";
    btn.title = label();
    btn.setAttribute("aria-expanded", String(expanded));
    btn.addEventListener("click", () => {
      expanded = !expanded;
      if (expanded) expandedRaces.add(raceKey);
      else expandedRaces.delete(raceKey);
      for (const r of extraRows) r.hidden = !expanded;
      btn.textContent = label();
      btn.title = label();
      btn.setAttribute("aria-expanded", String(expanded));
    });
    wrap.append(btn);
  }
  return wrap;
}

function renderTopRaces(): void {
  const data = topRaces;
  if (data) showPart("races", isPartShown(data));
  element("races-notice").textContent = !data ? t("racesOffline") : !data.enabled ? t("racesOff") : "";
  const on = !!data?.enabled;
  const running = clear("races-running");
  for (const entry of on ? data?.races ?? [] : []) {
    const race = entry.race;
    const box = node("article", "", "panel race-card");
    box.dataset.race = race.id;
    box.append(node("h4", raceTitle(race)));
    box.append(node("p", raceAbout(race), "muted"));
    box.append(node("p", `${t("racesEnds").replace("%s", raceCountdown(entry.end))} · ${t("racesEndsAt").replace("%s", bossClock(entry.end, getHostTimeZone())).replace("%s", bossClock(entry.end))}`, "race-time"));
    for (const table of entry.tables) {
      if (table.cls >= 0 && race.scope === "PerClass") box.append(node("h5", raceClass(table.cls)));
      box.append(raceTable(`${race.id}:${table.cls}`, race.kind, table.lines));
    }
    if (entry.tables.length === 0) box.append(node("p", t("racesNobody"), "muted"));
    const prizes = node("ul", "", "boss-news race-prizes");
    for (const prize of race.prizes) {
      const ranks = prize.to > prize.from ? t("racesRanks").replace("%d", String(prize.from)).replace("%d", String(prize.to)) : t("racesRank").replace("%d", String(prize.from));
      prizes.append(node("li", `${ranks}: ${rewardLine({ zen: prize.zen, coins: prize.coins, coinType: prize.coinType, items: prize.items })}`));
    }
    if (race.minimum > 1) prizes.append(node("li", t("racesMinimum").replace("%s", raceValue(race.kind, race.minimum)), "muted"));
    if (race.prizes.length > 0) {
      box.append(node("h5", t("racesPrizes")));
      box.append(prizes);
    }
    running.append(box);
  }
  if (on && !data?.races?.length) running.append(node("p", t("racesNone"), "muted"));
  const upcoming = clear("races-upcoming");
  for (const entry of on ? data?.upcoming ?? [] : []) {
    upcoming.append(node("li", `${raceTitle(entry.race)} · ${raceAbout(entry.race)} · ${t("racesStarts").replace("%s", bossClock(entry.start, getHostTimeZone())).replace("%s", bossClock(entry.start))}`));
  }
  element("races-upcoming-panel").hidden = !on || !data?.upcoming?.length;
  const history = clear("races-history");
  for (const result of on ? data?.history ?? [] : []) {
    const winners = result.tables.map((table) => {
      const first = table.lines[0];
      if (!first) return "";
      return `${table.cls >= 0 ? `${raceClass(table.cls)}: ` : ""}${first.name} (${raceValue(result.kind, first.value)})`;
    }).filter((w) => w.length > 0);
    history.append(node("li", `${bossClock(result.end, getHostTimeZone())} — ${raceTitle(result)}: ${winners.length > 0 ? winners.join(", ") : t("racesNobodyTook")}`));
  }
  if (on && !data?.history?.length) history.append(node("li", t("racesNoHistory"), "muted"));
}

async function refreshTopRaces(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/top-races"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicTopRaces;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid top races");
    topRaces = data;
    if (typeof data.now === "number") topRacesSkew = data.now - Date.now();
  } catch {
    topRaces = null;
  }
  renderTopRaces();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderTopRaces());
element("refresh").addEventListener("click", () => void refreshTopRaces());
void refreshTopRaces();
seasonFeedRefreshers.push(() => { void refreshTopRaces(); });
setInterval(() => {
  if (!document.hidden) void refreshTopRaces();
}, 60000);

// ---------- gift codes (the public codes, /website/gift-codes) ----------

interface PublicGiftCode {
  code: string; note: string; reward: PublicReward; usesLeft?: number;
  rules: { limit: string; start?: number; end?: number; minLevel: number; maxLevel: number; minResets: number; maxResets: number; classes: number[] };
}
interface PublicGiftCodes { enabled: boolean; website?: boolean; codes?: PublicGiftCode[] }
let giftCodes: PublicGiftCodes | null = null;

function renderGiftCodes(): void {
  const data = giftCodes;
  element("gift-notice").textContent = !data ? t("giftOffline") : !data.enabled ? t("giftOff") : data.website === false ? t("giftNoWebsite") : "";
  element("gift-account").hidden = !data?.enabled || data.website === false;
  const list = clear("gift-codes");
  const format = (value: number) => value.toLocaleString(language === "vi" ? "vi-VN" : "en-AU");
  for (const code of data?.enabled ? data.codes ?? [] : []) {
    const box = node("article", "", "panel gift-card");
    box.dataset.code = code.code;
    box.append(node("h4", code.code, "gift-code"));
    if (code.note) box.append(node("p", code.note, "muted"));
    box.append(node("p", rewardLine(code.reward), "gift-reward"));
    const r = code.rules;
    const rules: string[] = [r.limit === "OncePerCharacter" ? t("giftPerCharacter") : t("giftPerAccount")];
    if (r.minLevel > 0 || r.maxLevel > 0) rules.push(t("giftLevels").replace("%s", `${r.minLevel > 0 ? r.minLevel : 1}-${r.maxLevel > 0 ? r.maxLevel : "∞"}`));
    if (r.classes.length > 0) rules.push(r.classes.map((c) => raceClass(c)).join(", "));
    if (typeof code.usesLeft === "number") rules.push(t("giftLeft").replace("%s", format(code.usesLeft)));
    if (r.start && r.start > Date.now()) rules.push(t("giftFrom").replace("%s", bossClock(r.start, getHostTimeZone())).replace("%s", bossClock(r.start)));
    if (r.end) rules.push(t("giftUntil").replace("%s", bossClock(r.end, getHostTimeZone())).replace("%s", bossClock(r.end)));
    box.append(node("p", rules.join(" · "), "muted gift-rules"));
    list.append(box);
  }
  if (data?.enabled && !data.codes?.length) list.append(node("p", t("giftNone"), "muted"));
}

async function refreshGiftCodes(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/gift-codes"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicGiftCodes;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid gift codes");
    giftCodes = data;
  } catch {
    giftCodes = null;
  }
  renderGiftCodes();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderGiftCodes());
element("refresh").addEventListener("click", () => void refreshGiftCodes());
void refreshGiftCodes();
seasonFeedRefreshers.push(() => { void refreshGiftCodes(); });
setInterval(() => {
  if (!document.hidden) void refreshGiftCodes();
}, 120000);

// ---------- public item auctions (read-only, /website/auction) ----------

interface PublicAuctionItem {
  group: number;
  number: number;
  level: number;
  skill: boolean;
  luck: boolean;
  optionLevel: number;
  excellentOptions: number;
  nameEn: string;
  nameVi: string;
  icon: string;
}
interface PublicAuction {
  item: PublicAuctionItem;
  currency: string;
  startPrice: number;
  currentBid: number;
  bidCount: number;
  endsAt: number;
  seller?: string | null;
}
interface PublicAuctions {
  enabled: boolean;
  shown?: boolean;
  now?: number;
  showSeller?: boolean;
  auctions?: PublicAuction[];
}
let auctionsData: PublicAuctions | null = null;

function auctionItemOptions(item: PublicAuctionItem): string {
  const parts: string[] = [];
  if (item.skill) parts.push(t("auctionSkill"));
  if (item.luck) parts.push(t("auctionLuck"));
  if (item.optionLevel > 0) parts.push(`+${item.optionLevel * 4} ${t("auctionOption")}`);
  if (item.excellentOptions > 0) parts.push(t("auctionExcellent"));
  return parts.join(" · ");
}

function renderAuctions(): void {
  const data = auctionsData;
  const shown = data?.shown !== false;
  element("auction-nav").hidden = data !== null && !shown;
  element("auctions").hidden = data !== null && !shown;
  if (data !== null && !shown) return;
  element("auction-notice").textContent = !data
    ? t("auctionOffline")
    : !data.enabled
      ? t("auctionOff")
      : "";
  const list = clear("auction-list");
  const format = (value: number) => value.toLocaleString(language === "vi" ? "vi-VN" : "en-AU");
  const entries = data?.enabled ? data.auctions ?? [] : [];
  for (const entry of entries) {
    const box = node("article", "", "panel gift-card auction-card");
    const header = node("div", "", "auction-item-head");
    const img = document.createElement("img");
    img.src = entry.item.icon || `/item-icons/item_${entry.item.group}_${entry.item.number}_${entry.item.level}.png`;
    img.alt = "";
    img.width = 48;
    img.height = 48;
    img.loading = "lazy";
    img.decoding = "async";
    img.className = "auction-icon";
    img.addEventListener("error", () => { img.hidden = true; });
    const titleWrap = node("div", "", "auction-title-wrap");
    const rawName = (language === "vi" ? entry.item.nameVi : entry.item.nameEn) || entry.item.nameEn || entry.item.nameVi;
    const itemTitle = entry.item.level > 0 ? `${rawName} +${entry.item.level}` : rawName;
    titleWrap.append(node("h4", itemTitle, "gift-code"));
    const opts = auctionItemOptions(entry.item);
    if (opts) titleWrap.append(node("p", opts, "muted"));
    header.append(img, titleWrap);
    box.append(header);

    const price = entry.bidCount > 0 && entry.currentBid > 0 ? entry.currentBid : entry.startPrice;
    const priceLabel = entry.bidCount > 0 ? t("auctionHighestBid") : t("auctionStartBid");
    box.append(node("p", `${priceLabel}: ${format(price)} ${coinName(entry.currency)} (${t("auctionBids")}: ${format(entry.bidCount)})`, "gift-reward"));
    const meta: string[] = [`${t("auctionEnds")}: ${bossClock(entry.endsAt, getHostTimeZone())}`];
    if (data?.showSeller && entry.seller) meta.push(`${t("auctionSeller")}: ${entry.seller}`);
    box.append(node("p", meta.join(" · "), "muted gift-rules"));
    list.append(box);
  }
  if (data?.enabled && entries.length === 0) list.append(node("p", t("auctionNone"), "muted"));
}

async function refreshAuctions(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/auction"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicAuctions;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid auctions");
    auctionsData = data;
  } catch {
    auctionsData = null;
  }
  renderAuctions();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderAuctions());
element("refresh").addEventListener("click", () => void refreshAuctions());
void refreshAuctions();
seasonFeedRefreshers.push(() => { void refreshAuctions(); });
setInterval(() => {
  if (!document.hidden) void refreshAuctions();
}, 60000);

// ---------- resets (the month's reset ranking, relifes and the tiers, /website/resets) ----------

interface PublicResetEntry { rank: number; name: string; cls: number; value: number; resets: number; relifes: number }
interface PublicResetTier { from: number; to: number; fromLevel?: number; level: number; zen: number; zenTimesReset: boolean; coins: number; coinType: string; points: number; mode: "Total" | "Add" | "Keep"; dailyLimit: number }
interface PublicResets {
  enabled: boolean; month?: string; previousMonth?: string;
  monthly?: PublicResetEntry[]; previous?: PublicResetEntry[]; relifes?: PublicResetEntry[];
  rules?: {
    tiers: PublicResetTier[];
    vip?: { levelReduction: number; zenDiscount: number; coinsDiscount: number; extraDaily: number };
    relife?: { resetsNeeded: number; level: number; zen: number; coins: number; coinType: string; keepPercent: number; pointsPerRelife: number; maximum: number };
  };
}
let resetsData: PublicResets | null = null;

function fill(text: string, ...values: (string | number)[]): string {
  let index = 0;
  return text.replace(/%s/g, () => String(values[index++] ?? ""));
}

function resetCost(zen: number, coins: number, coinType: string, timesReset = false): string {
  const n = (value: number) => value.toLocaleString(language === "vi" ? "vi-VN" : "en-AU");
  const parts: string[] = [];
  if (zen > 0) parts.push(`${n(zen)} zen${timesReset ? " × n" : ""}`);
  if (coins > 0) parts.push(`${n(coins)} ${coinName(coinType)}`);
  return parts.length ? parts.join(" + ") : t("resetsFree");
}

function renderResets(): void {
  const data = resetsData;
  element("resets-notice").textContent = !data ? t("resetsOffline") : !data.enabled ? t("resetsOff") : "";
  element("resets-account").hidden = !data?.enabled;
  const on = !!data?.enabled;
  element("resets-month-title").textContent = fill(t("resetsMonth"), data?.month ?? "");
  element("resets-previous-title").textContent = fill(t("resetsPrevious"), data?.previousMonth ?? "");
  const rows = (entries: PublicResetEntry[] | undefined) => (on ? entries ?? [] : []).map((e) => [e.rank, e.name, raceClass(Math.floor(e.cls / 4)), e.value]);
  const headers: [string, boolean][] = [[t("rank"), false], [t("character"), false], [t("className"), false], [t("resetsCount"), true]];
  table("resets-monthly", headers, rows(data?.monthly), t("resetsNone"));
  table("resets-previous", headers, rows(data?.previous), t("resetsNone"));
  table("resets-relifes", [[t("rank"), false], [t("character"), false], [t("className"), false], [t("resetsRelifeCount"), true], [t("resets"), true]],
    (on ? data?.relifes ?? [] : []).map((e) => [e.rank, e.name, raceClass(Math.floor(e.cls / 4)), e.value, e.resets]), t("resetsNoRelifes"));
  const rules = clear("resets-rules");
  if (!on || !data?.rules) return;
  for (const tier of data.rules.tiers) {
    const mode = tier.mode === "Add" ? t("resetsModeAdd") : tier.mode === "Keep" ? t("resetsModeKeep") : t("resetsModeTotal");
    const range = tier.to >= 0 ? `${tier.from + 1}-${tier.to + 1}` : `${tier.from + 1}+`;
    const item = node("li", "");
    item.append(node("strong", fill(t("resetsTierRange"), range)), document.createTextNode(": " + fill(t("resetsTierLine"), Math.max(tier.level, tier.fromLevel ?? 0), resetCost(tier.zen, tier.coins, tier.coinType, tier.zenTimesReset), tier.points, mode, tier.dailyLimit > 0 ? tier.dailyLimit : t("resetsNoLimit"))));
    rules.append(item);
  }
  const vip = data.rules.vip;
  if (vip) rules.append(node("li", fill(t("resetsVipLine"), vip.levelReduction, vip.zenDiscount, vip.coinsDiscount, vip.extraDaily)));
  const relife = data.rules.relife;
  if (relife) rules.append(node("li", fill(t("resetsRelifeLine"), relife.resetsNeeded, relife.level, resetCost(relife.zen, relife.coins, relife.coinType), relife.keepPercent, relife.pointsPerRelife, relife.maximum > 0 ? relife.maximum : t("resetsNoLimit"))));
}

async function refreshResets(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/resets"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicResets;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid resets");
    resetsData = data;
  } catch {
    resetsData = null;
  }
  renderResets();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderResets());
element("refresh").addEventListener("click", () => void refreshResets());
void refreshResets();
seasonFeedRefreshers.push(() => { void refreshResets(); });
setInterval(() => {
  if (!document.hidden) void refreshResets();
}, 120000);

// ---------- top-up milestones (public tiers on home page, /website/topup-milestones) ----------

interface PublicMilestoneItem {
  group: number;
  number: number;
  level: number;
  quantity: number;
  name?: string;
}

interface PublicMilestoneStep {
  id: string;
  thresholdVnd: number;
  titleEn: string;
  titleVi: string;
  coinType: string;
  coins: number;
  zen: number;
  items: PublicMilestoneItem[];
}

interface PublicTopUpMilestones {
  enabled: boolean;
  steps?: PublicMilestoneStep[];
}

let publicMilestones: PublicTopUpMilestones | null = null;

function renderPublicMilestones(): void {
  const section = document.getElementById("topup-milestones-section");
  if (!section) return;
  const data = publicMilestones;
  if (!data?.enabled || !data.steps?.length) {
    section.hidden = true;
    return;
  }
  section.hidden = false;
  const vi = document.documentElement.lang === "vi";
  element("topup-milestones-heading").textContent = vi ? "Mốc nạp" : "Top-up milestones";
  element("topup-milestones-notice").textContent = vi
    ? "Nhận thưởng một lần mỗi mốc khi tổng tiền nạp tích lũy đạt ngưỡng."
    : "Claim each milestone reward once when cumulative confirmed top-ups pass the threshold.";
  const list = clear("topup-milestones-list");
  for (const step of data.steps) {
    const card = document.createElement("article");
    card.className = "panel";
    const h3 = document.createElement("h3");
    h3.textContent = `${step.thresholdVnd.toLocaleString(vi ? "vi-VN" : "en-AU")} VND — ${vi && step.titleVi ? step.titleVi : step.titleEn}`;
    const rewards: string[] = [];
    if (step.coins > 0) rewards.push(`${step.coins.toLocaleString(vi ? "vi-VN" : "en-AU")} ${coinName(step.coinType)}`);
    if (step.zen > 0) rewards.push(`${step.zen.toLocaleString(vi ? "vi-VN" : "en-AU")} Zen`);
    for (const item of step.items) {
      rewards.push(`${item.name ? localized(item.name) : `${vi ? "Vật phẩm" : "Item"} ${item.group}:${item.number}`}${item.level > 0 ? ` +${item.level}` : ""} ×${item.quantity}`);
    }
    const p = document.createElement("p");
    p.textContent = rewards.join(" · ");
    card.append(h3, p);
    list.append(card);
  }
}

async function refreshPublicMilestones(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/topup-milestones"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    publicMilestones = (await response.json()) as PublicTopUpMilestones;
  } catch {
    publicMilestones = null;
  }
  renderPublicMilestones();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderPublicMilestones());
element("refresh").addEventListener("click", () => void refreshPublicMilestones());
void refreshPublicMilestones();
seasonFeedRefreshers.push(() => { void refreshPublicMilestones(); });

// ---------- full event, invasion & boss timetable (/website/timetable) ----------

interface PublicTimetableEntry {
  id: string;
  category: "event" | "invasion" | "boss" | "custom";
  nameEn: string;
  nameVi: string;
  mapsEn: string;
  mapsVi: string;
  dropsEn: string;
  dropsVi: string;
  schedule: string;
  durationMin: number;
  active: boolean;
  nextStart: number | null;
  endsAt: number | null;
}

interface PublicTimetable {
  v: number;
  off?: boolean;
  now: number;
  timeZone: string;
  entries: PublicTimetableEntry[];
  findGmWinners?: { name: string; map: string; coins: number; coinType: string; zen: number; at: number }[];
}

let timetableData: PublicTimetable | null = null;
let timetableFilter: "all" | "event" | "invasion" | "boss" = "all";

function formatSydneyOrLocal(atMs: number | null, timeZone?: string): string {
  if (!atMs) return "—";
  return new Intl.DateTimeFormat(language === "vi" ? "vi-VN" : "en-AU", {
    weekday: "short",
    hour: "2-digit",
    minute: "2-digit",
    hour12: false,
    ...(timeZone ? { timeZone } : {}),
  }).format(atMs);
}

function renderTimetable(): void {
  const filters = clear("timetable-filters");
  const filterDefs: ["all" | "event" | "invasion" | "boss", string][] = [
    ["all", t("ttAll")],
    ["event", t("ttEvents")],
    ["invasion", t("ttInvasions")],
    ["boss", t("ttBosses")],
  ];
  for (const [key, label] of filterDefs) {
    const btn = node("button", label, key === timetableFilter ? "btn" : "btn muted") as HTMLButtonElement;
    btn.type = "button";
    btn.addEventListener("click", () => {
      timetableFilter = key;
      renderTimetable();
    });
    filters.append(btn);
  }

  const notice = element("timetable-notice");
  const gmEl = element("timetable-gm-winners");
  if (!timetableData || timetableData.off) {
    notice.textContent = timetableData?.off ? t("ttOffline") : "";
    table("timetable-table", [], [], timetableData ? "" : t("ttOffline"));
    gmEl.textContent = "";
    return;
  }

  notice.textContent = "";
  const tz = timetableData.timeZone || getHostTimeZone();
  const rows = timetableData.entries
    .filter((entry) => timetableFilter === "all" || entry.category === timetableFilter)
    .map((entry) => {
      const name = language === "vi" ? entry.nameVi : entry.nameEn;
      const map = language === "vi" ? entry.mapsVi : entry.mapsEn;
      const drops = language === "vi" ? entry.dropsVi : entry.dropsEn;
      const status = entry.active
        ? t("ttActive")
        : entry.nextStart
          ? (() => {
              const sec = Math.max(0, Math.round((entry.nextStart - Date.now()) / 1000));
              const h = Math.floor(sec / 3600);
              const m = Math.floor((sec % 3600) / 60);
              return h > 0 ? `${h}h ${m}m` : `${m}m`;
            })()
          : "—";
      return [
        name,
        formatSydneyOrLocal(entry.nextStart, tz),
        formatSydneyOrLocal(entry.nextStart),
        status,
        map || "—",
        drops || "—",
        entry.schedule || "—",
      ];
    });

  table(
    "timetable-table",
    [
      [t("ttColName"), false],
      [t("ttColSydney"), false],
      [t("ttColLocal"), false],
      [t("ttColCountdown"), false],
      [t("ttColMap"), false],
      [t("ttColDrops"), false],
      [t("ttColSchedule"), false],
    ],
    rows,
    t("ttNone"),
  );

  const winners = timetableData.findGmWinners ?? [];
  gmEl.textContent = winners.length
    ? `${t("ttGmWinners")}: ` + winners.slice(0, 5).map((w) => `${w.name} (${w.map})`).join(", ")
    : "";
}

async function refreshTimetable(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/timetable"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicTimetable;
    if (typeof data !== "object" || data === null || !Array.isArray(data.entries)) throw new Error("Invalid timetable");
    timetableData = data;
    if (typeof data.timeZone === "string") setHostTimeZone(data.timeZone);
  } catch {
    timetableData = null;
  }
  renderTimetable();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderTimetable());
element("refresh").addEventListener("click", () => void refreshTimetable());
void refreshTimetable();
seasonFeedRefreshers.push(() => { void refreshTimetable(); });
setInterval(() => {
  if (!document.hidden) void refreshTimetable();
}, 60000);

// ---------- daily lucky number (public draws on home page, /website/lucky-number) ----------

interface PublicLuckyNumber {
  enabled: boolean;
  roundKey: string;
  nextDrawAt: number;
  timeZone: string;
  minNumber: number;
  maxNumber: number;
  entryCostZen?: number;
  odds: { exactPercent: number; lastDigitPercent: number };
  prizes: {
    exact: { coins: number; coinType: string; jewelCount: number; jewelName: string };
    lastDigit: { enabled: boolean; coins: number; coinType: string; jewelCount: number; jewelName: string };
  };
  recentDraws: { dateKey: string; winningNumber: number; winners: { name: string; number: number; tier: string }[] }[];
}

let luckyData: PublicLuckyNumber | null = null;

function renderLuckyNumber(): void {
  const notice = element("lucky-notice");
  const summary = element("lucky-summary");
  const drawTime = element("lucky-draw-time");
  if (!luckyData || !luckyData.enabled || !luckyData.prizes?.exact || !luckyData.odds) {
    notice.textContent = t("luckyOffline");
    summary.textContent = "";
    drawTime.textContent = "";
    table("lucky-draws", [], [], "");
    return;
  }

  notice.textContent = "";
  // A season without a cash shop gives no coins: its prize is only the item.
  const { coins, coinType, jewelCount, jewelName } = luckyData.prizes.exact;
  const exactPrize = [coins > 0 && `${coins} ${coinName(coinType)}`, jewelCount > 0 && `${jewelCount}x ${jewelName}`].filter(Boolean).join(" + ");
  const locale = language === "vi" ? "vi-VN" : "en-US";
  const feeText = typeof luckyData.entryCostZen === "number"
    ? (luckyData.entryCostZen > 0 ? `${t("luckyFee")}: ${luckyData.entryCostZen.toLocaleString(locale)} Zen` : t("luckyFree"))
    : "";
  drawTime.textContent = `${luckyData.roundKey} · Sydney ${new Intl.DateTimeFormat(language === "vi" ? "vi-VN" : "en-AU", { hour: "2-digit", minute: "2-digit", hour12: false, timeZone: luckyData.timeZone || getHostTimeZone() }).format(luckyData.nextDrawAt)}`;
  summary.textContent = [
    `${luckyData.minNumber}–${luckyData.maxNumber}`,
    `${luckyData.odds.exactPercent}% ${t("luckyExact")}`,
    feeText,
    exactPrize,
  ].filter(Boolean).join(" · ");
  table(
    "lucky-draws",
    [[t("luckyDate"), false], [t("luckyWinning"), true], [t("luckyWinners"), false]],
    luckyData.recentDraws.map((d) => [
      d.dateKey,
      `#${String(d.winningNumber).padStart(2, "0")}`,
      d.winners.length ? d.winners.map((w) => `${w.name} (#${String(w.number).padStart(2, "0")})`).join(", ") : "—",
    ]),
    t("luckyNone"),
  );
}

async function refreshLuckyNumber(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/lucky-number"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    luckyData = (await response.json()) as PublicLuckyNumber;
  } catch {
    luckyData = null;
  }
  renderLuckyNumber();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderLuckyNumber());
element("refresh").addEventListener("click", () => void refreshLuckyNumber());
void refreshLuckyNumber();
seasonFeedRefreshers.push(() => { void refreshLuckyNumber(); });
setInterval(() => {
  if (!document.hidden) void refreshLuckyNumber();
}, 60000);

// ---------- marriage couples registry (public, /website/marriage) ----------

interface PublicMarriage {
  enabled: boolean;
  rules: { minLevel: number; partyExpBonusPercent: number; partyDefenseBonus: number; ceremonyZenCost: number };
  couples: { partnerA: string; partnerB: string; title: string; marriedAt: number; days: number }[];
}

let marriageData: PublicMarriage | null = null;

function renderMarriage(): void {
  const notice = element("marriage-notice");
  const rulesEl = element("marriage-rules");
  if (!marriageData || !marriageData.enabled || !marriageData.rules) {
    notice.textContent = t("marriageOffline");
    rulesEl.textContent = "";
    table("marriage-couples", [], [], "");
    return;
  }

  notice.textContent = "";
  rulesEl.textContent = language === "vi"
    ? `Cấp ${marriageData.rules.minLevel}+ · +${marriageData.rules.partyExpBonusPercent}% EXP · +${marriageData.rules.partyDefenseBonus} Phòng thủ`
    : `Lv ${marriageData.rules.minLevel}+ · +${marriageData.rules.partyExpBonusPercent}% EXP · +${marriageData.rules.partyDefenseBonus} Def`;
  table(
    "marriage-couples",
    [[t("marriagePair"), false], [t("marriageCoupleTitle"), false], [t("marriageDate"), false], [t("marriageDays"), true]],
    marriageData.couples.map((c) => [
      `${c.partnerA} ♥ ${c.partnerB}`,
      c.title || "—",
      new Intl.DateTimeFormat(language === "vi" ? "vi-VN" : "en-AU", { dateStyle: "medium", timeZone: getHostTimeZone() }).format(c.marriedAt),
      c.days,
    ]),
    t("marriageNone"),
  );
}

async function refreshMarriage(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/marriage"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    marriageData = (await response.json()) as PublicMarriage;
  } catch {
    marriageData = null;
  }
  renderMarriage();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderMarriage());
element("refresh").addEventListener("click", () => void refreshMarriage());
void refreshMarriage();
seasonFeedRefreshers.push(() => { void refreshMarriage(); });
setInterval(() => {
  if (!document.hidden) void refreshMarriage();
}, 120000);

interface PublicMarketListing {
  id: string;
  sellerName: string;
  currency: string;
  price: number;
  expiresAt: number;
  item: { NameEn: string; NameVi: string; Level: number };
}
interface PublicMarket {
  /** Set when the server's own rules don't allow the market. */
  feature?: string;
  v: number;
  enabled: boolean;
  listings?: PublicMarketListing[];
  rules?: { feePercent?: number; accessFee?: number; buyerAccessFee?: number; accessCoin?: string };
}
let marketData: PublicMarket | null = null;
// Each season's server has its own market; disabled Season 6.3 is hidden and Season 9 / Classic 0.97d show when active (seasons.json).
let marketSeason: "s6" | "s9" | "classic" = "s6";
let marketHasSeasonSix = true;
let marketHasSeasonNine = false;
let marketHasClassic = false;

function renderMarketSeasons(): void {
  const available: readonly ("s6" | "s9" | "classic")[] = [
    ...(marketHasSeasonSix ? ["s6" as const] : []),
    ...(marketHasSeasonNine ? ["s9" as const] : []),
    ...(marketHasClassic ? ["classic" as const] : []),
  ];
  if (available.length > 0 && !available.includes(marketSeason)) {
    marketSeason = available[0];
  }

  const picker = element("market-seasons");
  picker.hidden = available.length <= 1;
  picker.replaceChildren();
  if (available.length <= 1) return;
  picker.setAttribute("aria-label", t("marketServer"));
  picker.append(node("span", `${t("marketServer")}:`));
  for (const key of available) {
    const choice = document.createElement("button");
    choice.type = "button";
    choice.dataset.season = key;
    choice.textContent = key === "s6" ? "Season 6" : key === "s9" ? "Season 9" : "Classic 0.97d";
    choice.setAttribute("aria-pressed", String(marketSeason === key));
    choice.addEventListener("click", () => {
      marketSeason = key;
      renderMarketSeasons();
      void refreshMarket();
    });
    picker.append(choice);
  }
}

function renderMarket(): void {
  const notice = element("market-notice");
  const data = marketData;
  // The host may not use the market: the page doesn't show it at all. A market which is only switched off says so.
  const locked = data !== null && !data.enabled && typeof data.feature === "string";
  element("market").hidden = locked;
  element("market-nav").hidden = locked;
  const vi = language === "vi";
  if (data === null) notice.textContent = t("marketOffline");
  else if (!data.enabled) notice.textContent = t("marketOff");
  else notice.textContent = "";
  const listings = data && data.enabled ? data.listings ?? [] : [];
  const rules = data?.enabled ? data.rules : undefined;
  element("market-fees").textContent = rules && typeof rules.accessFee === "number"
    ? t("marketFees")
      .replace("{buy}", `${(rules.buyerAccessFee ?? 0).toLocaleString()} ${coinName(rules.accessCoin ?? "WCoinC")}`)
      .replace("{sell}", `${rules.accessFee.toLocaleString()} ${coinName(rules.accessCoin ?? "WCoinC")}`)
      .replace("{tax}", String(rules.feePercent ?? 0))
    : "";
  const fmt = new Intl.DateTimeFormat(vi ? "vi-VN" : "en-AU", { month: "short", day: "2-digit", hour: "2-digit", minute: "2-digit", hour12: false, timeZone: getHostTimeZone() });
  const rows = listings.map((l) => {
    const nm = (vi ? l.item.NameVi : l.item.NameEn) || l.item.NameEn;
    return [
      l.item.Level > 0 ? `${nm} +${l.item.Level}` : nm,
      l.sellerName,
      `${l.price.toLocaleString()} ${coinName(l.currency)}`,
      fmt.format(l.expiresAt),
    ];
  });
  table("market-table", [
    [t("marketItem"), false],
    [t("marketSeller"), false],
    [t("marketPrice"), true],
    [t("marketExpires"), false],
  ], rows, t("marketNone"));
}

async function refreshMarket(): Promise<void> {
  try {
    const marketEndpoint = marketSeason === "s9" ? "/website/market/s9" : marketSeason === "classic" ? "/website/market/classic" : "/website/market";
    const response = await fetch(marketEndpoint, { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicMarket;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid market");
    marketData = data;
  } catch {
    marketData = null;
  }
  renderMarket();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => { renderMarketSeasons(); renderMarket(); renderJewelBank(); });
element("refresh").addEventListener("click", () => { void refreshMarket(); void refreshJewelBank(); });
void refreshMarket();
void (async () => {
  try {
    const response = await fetch("/data/seasons.json", { cache: "no-store", signal: AbortSignal.timeout(5000) });
    const seasons = response.ok ? (await response.json()) as { s6?: boolean; connect?: { s6?: number | null; s9?: number | null; classic?: number | null } } : null;
    marketHasSeasonSix = seasons?.s6 !== false && typeof seasons?.connect?.s6 === "number";
    marketHasSeasonNine = typeof seasons?.connect?.s9 === "number";
    marketHasClassic = typeof seasons?.connect?.classic === "number";
    const firstAvailable: "s6" | "s9" | "classic" | null = marketHasSeasonSix
      ? "s6"
      : marketHasSeasonNine
        ? "s9"
        : marketHasClassic
          ? "classic"
          : null;
    if (!marketHasSeasonSix && firstAvailable && marketSeason === "s6") {
      marketSeason = firstAvailable;
      renderMarketSeasons();
      void refreshMarket();
      return;
    }
  } catch {
    marketHasSeasonSix = true;
    marketHasSeasonNine = false;
    marketHasClassic = false;
  }
  renderMarketSeasons();
})();
setInterval(() => {
  if (!document.hidden) void refreshMarket();
}, 120000);

interface ArenaRow { name: string; className: string; rating: number; wins: number; losses: number; weekWins: number; weekLosses: number }
interface GuildWarRow { name: string; wins: number; losses: number }
interface PublicArena { enabled: boolean; shown?: boolean; week?: string; allTime?: ArenaRow[]; thisWeek?: ArenaRow[]; guildChampion?: string | null; guildWeek?: GuildWarRow[] }
let arenaData: PublicArena | null = null;

function renderArena(): void {
  // The Arena's section shows only while the Arena runs.
  const on = arenaData?.enabled === true;
  element("arena").hidden = !on;
  element("arena-nav").hidden = !on;
  if (arenaData) {
    arenaLaddersShown = isPartShown(arenaData);
    if (!arenaLaddersShown) showPart("arena", false);
    for (const label of document.querySelectorAll<HTMLElement>('[data-t="explore"]')) label.textContent = t("explore");
  }
  if (!on || !arenaData) return;
  const headers: [string, boolean][] = [[t("arenaRank"), true], [t("arenaPlayer"), false], [t("arenaClass"), false], [t("arenaRating"), true], [t("arenaWinsLosses"), true]];
  table("arena-week-table", headers, (arenaData.thisWeek ?? []).map((r, i) => [i + 1, r.name, r.className, r.rating, `${r.weekWins} / ${r.weekLosses}`]), t("arenaNone"));
  table("arena-all-table", headers, (arenaData.allTime ?? []).map((r, i) => [i + 1, r.name, r.className, r.rating, `${r.wins} / ${r.losses}`]), t("arenaNone"));
  const guildHeaders: [string, boolean][] = [[t("arenaRank"), true], [t("arenaGuild"), false], [t("arenaWinsLosses"), true]];
  table("arena-guild-table", guildHeaders, (arenaData.guildWeek ?? []).map((r, i) => [i + 1, r.name, `${r.wins} / ${r.losses}`]), t("arenaGuildNone"));
  element("arena-guild-champion").textContent = arenaData.guildChampion ? t("arenaGuildChampion").replace("{guild}", arenaData.guildChampion) : "";
}

async function refreshArena(): Promise<void> {
  try {
    const response = await fetch("/website/arena", { cache: "no-store", signal: AbortSignal.timeout(10000) });
    const data = response.ok ? (await response.json()) as PublicArena : null;
    arenaData = data && typeof data.enabled === "boolean" ? data : null;
  } catch {
    arenaData = null;
  }
  renderArena();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => { renderArena(); });
void refreshArena();
setInterval(() => {
  if (!document.hidden) void refreshArena();
}, 120000);

interface PublicJewelBank {
  v: number;
  enabled: boolean;
  jewels?: { key: string; nameEn: string; nameVi: string; enabled: boolean; maxCapacity: number }[];
}
let jbData: PublicJewelBank | null = null;

function renderJewelBank(): void {
  const notice = element("jb-notice");
  const data = jbData;
  const vi = language === "vi";
  if (data === null) notice.textContent = t("jbOffline");
  else if (!data.enabled) notice.textContent = t("jbOff");
  else notice.textContent = "";
  const list = data && data.enabled ? (data.jewels ?? []).filter((j) => j.enabled) : [];
  const rows = list.map((j) => [vi ? j.nameVi : j.nameEn, j.maxCapacity.toLocaleString()]);
  table("jb-table", [[t("jbJewel"), false], [t("jbCap"), true]], rows, t("jbNone"));
}

async function refreshJewelBank(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/jewel-bank"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicJewelBank;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid jewel bank");
    jbData = data;
  } catch {
    jbData = null;
  }
  renderJewelBank();
}

void refreshJewelBank();
seasonFeedRefreshers.push(() => { void refreshJewelBank(); });
setInterval(() => {
  if (!document.hidden) void refreshJewelBank();
}, 120000);

interface PublicCatchup {
  v: number;
  enabled: boolean;
  nextDayAt?: number;
  levelCap?: { enabled: boolean; todayCap: number; initialCap: number; hardMax: number; perDay: number; triggered: boolean; firstPlayer: string };
  resetCap?: { enabled: boolean; todayDailyLimit: number; perDay: number; hardMax: number; triggered: boolean; firstPlayer: string };
}
let catchupData: PublicCatchup | null = null;

function renderCatchup(): void {
  const notice = element("catchup-notice");
  const cards = clear("catchup-cards");
  const data = catchupData;
  if (data === null) { notice.textContent = t("cuOffline"); return; }
  if (!data.enabled) { notice.textContent = t("cuOff"); return; }
  notice.textContent = "";

  const fmt = new Intl.DateTimeFormat(language === "vi" ? "vi-VN" : "en-AU", { month: "short", day: "2-digit", hour: "2-digit", minute: "2-digit", hour12: false, timeZone: getHostTimeZone() });
  if (data.levelCap?.enabled) {
    const l = data.levelCap;
    const card = node("article", "panel");
    card.append(node("h3", fill(t("cuLevelCap"), l.todayCap, l.hardMax)));
    card.append(node("p", l.triggered ? fill(t("cuUnlockedBy"), l.firstPlayer, l.perDay) : fill(t("cuWaiting"), l.perDay, l.initialCap)));
    if (data.nextDayAt) card.append(node("p", fill(t("cuNextRise"), fmt.format(data.nextDayAt))));
    cards.append(card);
  }

  if (data.resetCap?.enabled) {
    const r = data.resetCap;
    const card = node("article", "panel");
    card.append(node("h3", fill(t("cuResetCap"), r.todayDailyLimit)));
    cards.append(card);
  }
}

async function refreshCatchup(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/catchup"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicCatchup;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid catchup");
    catchupData = data;
  } catch {
    catchupData = null;
  }
  renderCatchup();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => { renderCatchup(); renderSeasonPlan(); });
element("refresh").addEventListener("click", () => { void refreshCatchup(); void refreshSeasonPlan(); });
void refreshCatchup();
seasonFeedRefreshers.push(() => { void refreshCatchup(); });
setInterval(() => {
  if (!document.hidden) void refreshCatchup();
}, 120000);

interface PublicSeasonStage {
  id: string;
  nameEn: string;
  nameVi: string;
  descriptionEn: string;
  descriptionVi: string;
  unlocked: boolean;
  unlockAt: number | null;
  requiredBossId: string;
  requiredBossKills: number;
  currentBossKills: number;
  requiredPlayerLevel: number;
  requiredPlayersCount: number;
  currentPlayers: number;
}
interface PublicSeasonPlan {
  v: number;
  enabled: boolean;
  stages?: PublicSeasonStage[];
}
let spData: PublicSeasonPlan | null = null;

function renderSeasonPlan(): void {
  const notice = element("sp-notice");
  const wrap = clear("sp-timeline");
  const data = spData;
  const vi = language === "vi";
  if (data === null) { notice.textContent = t("spOffline"); return; }
  if (!data.enabled) { notice.textContent = t("spOff"); return; }
  notice.textContent = "";

  const fmt = new Intl.DateTimeFormat(vi ? "vi-VN" : "en-AU", { month: "short", day: "2-digit", hour: "2-digit", minute: "2-digit", hour12: false, timeZone: getHostTimeZone() });
  for (const st of data.stages ?? []) {
    const card = node("article", "panel");
    const status = st.unlocked ? t("spOpen") : t("spLocked");
    card.append(node("h3", `${(vi ? st.nameVi : st.nameEn) || st.nameEn} — [${status}]`));
    card.append(node("p", (vi ? st.descriptionVi : st.descriptionEn) || st.descriptionEn));
    const parts: string[] = [];
    if (st.unlockAt) parts.push(`${vi ? "Ngày (Sydney)" : "Date (Sydney)"}: ${fmt.format(st.unlockAt)}`);
    if (st.requiredBossId) parts.push(`Boss: ${st.requiredBossId} (${st.currentBossKills}/${Math.max(1, st.requiredBossKills)})`);
    if (st.requiredPlayerLevel > 0 && st.requiredPlayersCount > 0) parts.push(`${vi ? "Cấp" : "Lv."} ${st.requiredPlayerLevel}: ${st.currentPlayers}/${st.requiredPlayersCount}`);
    if (parts.length > 0) card.append(node("p", parts.join(" • ")));
    wrap.append(card);
  }
}

async function refreshSeasonPlan(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/season-plan"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicSeasonPlan;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid season plan");
    spData = data;
  } catch {
    spData = null;
  }
  renderSeasonPlan();
}

void refreshSeasonPlan();
seasonFeedRefreshers.push(() => { void refreshSeasonPlan(); });
setInterval(() => {
  if (!document.hidden) void refreshSeasonPlan();
}, 120000);

interface PublicLeftoversRecipe {
  id: string;
  nameEn: string;
  nameVi: string;
  enabled: boolean;
  successRatePercent: number;
  zenCost: number;
  inputs: { nameEn: string; nameVi: string; count: number }[];
}

interface PublicLeftoversOffer {
  id: string;
  nameEn: string;
  nameVi: string;
  enabled: boolean;
  inputCount: number;
  rewardCoins: number;
  rewardZen: number;
  rewardItemCount: number;
}

interface PublicLeftovers {
  enabled: boolean;
  exchangeNpcNumber?: number;
  effectiveMaxBoxLevel?: number;
  recipes?: PublicLeftoversRecipe[];
  offers?: PublicLeftoversOffer[];
}

let leftoversData: PublicLeftovers | null = null;

function renderLeftovers(): void {
  const on = Boolean(leftoversData?.enabled);
  const body = element("leftovers-body");
  const empty = element("leftovers-empty");
  const note = element("leftovers-note");
  body.hidden = !on;
  empty.hidden = on;
  empty.textContent = on ? "" : t("leftoversEmpty");
  note.textContent = on
    ? fill(t("leftoversCapNote"), leftoversData?.effectiveMaxBoxLevel ?? 5, leftoversData?.exchangeNpcNumber ?? 0)
    : "";
  if (!on) return;
  const isVi = language === "vi";
  table(
    "leftovers-recipes",
    [[t("leftoversRecipeCol"), false], [t("leftoversInputsCol"), false], [t("leftoversRateCol"), true]],
    (leftoversData?.recipes ?? []).filter((r) => r.enabled).map((r) => [
      isVi ? r.nameVi : r.nameEn,
      r.inputs.map((i) => `${i.count}x ${isVi ? i.nameVi : i.nameEn}`).join(", "),
      `${r.successRatePercent}% · ${r.zenCost.toLocaleString()} Zen`,
    ]),
    t("empty"),
  );
  table(
    "leftovers-offers",
    [[t("leftoversOfferCol"), false], [t("leftoversNeedCol"), true], [t("leftoversRewardCol"), true]],
    (leftoversData?.offers ?? []).filter((o) => o.enabled).map((o) => [
      isVi ? o.nameVi : o.nameEn,
      String(o.inputCount),
      `${o.rewardCoins > 0 ? `${o.rewardCoins} ${isVi ? "Xu" : "Coins"} ` : ""}${o.rewardZen > 0 ? `${o.rewardZen.toLocaleString()} Zen` : ""}`.trim() || (isVi ? "Phần thưởng" : "Reward"),
    ]),
    t("empty"),
  );
}

async function refreshLeftovers(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/leftovers"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicLeftovers;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid leftovers");
    leftoversData = data;
  } catch {
    leftoversData = null;
  }
  renderLeftovers();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderLeftovers());
element("refresh").addEventListener("click", () => void refreshLeftovers());
void refreshLeftovers();
seasonFeedRefreshers.push(() => { void refreshLeftovers(); });
setInterval(() => {
  if (!document.hidden) void refreshLeftovers();
}, 120000);

interface PublicMountTierRow {
  id: string;
  nameEn: string;
  nameVi: string;
  shardsRequired: number;
  previousTierId: string;
  previousMountsRequired: number;
  zenCost: number;
  pveDefenseBonus: number;
  bonusExpPercent: number;
  bonusZenPercent: number;
  collectorsCount: number;
}

interface PublicMounts {
  enabled: boolean;
  goldenDropChancePercent?: number;
  shardsPerGoldenBoss?: number;
  totalCollectors?: number;
  tiers?: PublicMountTierRow[];
}

let mountsData: PublicMounts | null = null;

function renderMounts(): void {
  const on = Boolean(mountsData?.enabled);
  const body = element("mounts-body");
  const empty = element("mounts-empty");
  const note = element("mounts-note");
  body.hidden = !on;
  empty.hidden = on;
  empty.textContent = on ? "" : t("mountsEmpty");
  note.textContent = on
    ? fill(t("mountsNote"), mountsData?.shardsPerGoldenBoss ?? 2, mountsData?.goldenDropChancePercent ?? 100, mountsData?.totalCollectors ?? 0)
    : "";
  if (!on) return;
  const isVi = language === "vi";
  note.textContent += ` ${mountTooltip(isVi ? "vi" : "en")}`;
  table(
    "mounts-table",
    [[t("mountsTierCol"), false], [t("mountsReqCol"), false], [t("mountsBonusCol"), false], [t("mountsOwnersCol"), true]],
    (mountsData?.tiers ?? []).map((tier) => [
      isVi ? tier.nameVi : tier.nameEn,
      [
        `${tier.shardsRequired} ${isVi ? "mảnh" : "shards"}`,
        ...(tier.previousTierId && tier.previousMountsRequired > 0 ? [`${tier.previousMountsRequired}x ${mountTierName(mountsData?.tiers ?? [], tier.previousTierId, isVi ? "vi" : "en")}`] : []),
        ...(tier.zenCost > 0 ? [`${Number(tier.zenCost).toLocaleString()} Zen`] : []),
      ].join(" + "),
      mountBonusText(tier, isVi ? "vi" : "en"),
      tier.collectorsCount,
    ]),
    t("empty"),
  );
}

async function refreshMounts(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/mounts"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicMounts;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid mounts");
    mountsData = data;
  } catch {
    mountsData = null;
  }
  renderMounts();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderMounts());
element("refresh").addEventListener("click", () => void refreshMounts());
void refreshMounts();
seasonFeedRefreshers.push(() => { void refreshMounts(); });
setInterval(() => {
  if (!document.hidden) void refreshMounts();
}, 120000);

interface PublicPartyAd {
  leaderName: string;
  mapName: string;
  spotName: string;
  hasPassword: boolean;
  memberCount: number;
  maxSize: number;
}

interface PublicPartySpots {
  enabled: boolean;
  huntingSpots?: string[];
  ads?: PublicPartyAd[];
}

let partySpotsData: PublicPartySpots | null = null;

function renderPartySpots(): void {
  const on = Boolean(partySpotsData?.enabled);
  const body = element("party-spots-body");
  const empty = element("party-spots-empty");
  const note = element("party-spots-note");
  body.hidden = !on;
  empty.hidden = on;
  empty.textContent = on ? "" : t("partySpotsEmpty");
  note.textContent = on ? fill(t("partySpotsNote"), (partySpotsData?.huntingSpots ?? []).length) : "";
  if (!on) return;
  table(
    "party-spots-table",
    [[t("partySpotsLeaderCol"), false], [t("partySpotsSpotCol"), false], [t("partySpotsMembersCol"), true], [t("partySpotsModeCol"), false]],
    (partySpotsData?.ads ?? []).map((ad) => [
      ad.leaderName,
      `${ad.spotName} (${ad.mapName})`,
      `${ad.memberCount}/${ad.maxSize}`,
      ad.hasPassword ? t("partySpotsLocked") : t("partySpotsOpen"),
    ]),
    t("partySpotsNone"),
  );
}

async function refreshPartySpots(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/party-spots"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicPartySpots;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid party spots");
    partySpotsData = data;
  } catch {
    partySpotsData = null;
  }
  renderPartySpots();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderPartySpots());
element("refresh").addEventListener("click", () => void refreshPartySpots());
void refreshPartySpots();
seasonFeedRefreshers.push(() => { void refreshPartySpots(); });
setInterval(() => {
  if (!document.hidden) void refreshPartySpots();
}, 120000);

interface PublicNewsPost {
  id: string;
  titleEn: string;
  titleVi: string;
  bodyEn: string;
  bodyVi: string;
  imageUrl?: string;
  publishAtUtc: number;
  publishSydney?: string;
  pinned?: boolean;
  author?: string;
}

interface PublicNewsResponse {
  enabled: boolean;
  allowWebsite?: boolean;
  posts?: PublicNewsPost[];
}

let newsData: PublicNewsResponse | null = null;

function safeNewsImg(url: string | undefined): string {
  if (!url) return "";
  const trimmed = url.trim();
  if (trimmed.startsWith("/") && !trimmed.startsWith("//")) return trimmed;
  if (/^https?:\/\//i.test(trimmed)) return trimmed;
  return "";
}

function renderNews(): void {
  const list = element("news-list");
  const notice = element("news-notice");
  list.replaceChildren();
  if (!newsData) {
    notice.textContent = t("newsOffline");
    return;
  }
  if (!newsData.enabled || newsData.allowWebsite === false) {
    notice.textContent = t("newsOff");
    return;
  }
  const posts = newsData.posts ?? [];
  if (!posts.length) {
    notice.textContent = t("newsEmpty");
    return;
  }
  notice.textContent = "";
  const vi = document.documentElement.lang === "vi";
  for (const post of posts) {
    const card = document.createElement("article");
    card.className = "panel";

    const meta = document.createElement("p");
    meta.className = "muted";
    const sydneyLabel = post.publishSydney ? fill(t("newsAtSydney"), post.publishSydney) : "";
    const pinPrefix = post.pinned ? `[${t("newsPinned")}] ` : "";
    const authorSuffix = post.author ? ` · ${post.author}` : "";
    meta.textContent = `${pinPrefix}${sydneyLabel}${authorSuffix}`.trim();

    const heading = document.createElement("h3");
    heading.textContent = (vi ? post.titleVi || post.titleEn : post.titleEn || post.titleVi) || "";

    const body = document.createElement("p");
    body.style.whiteSpace = "pre-line";
    body.textContent = (vi ? post.bodyVi || post.bodyEn : post.bodyEn || post.bodyVi) || "";

    card.append(meta, heading, body);

    const imgUrl = safeNewsImg(post.imageUrl);
    if (imgUrl) {
      const img = document.createElement("img");
      img.src = imgUrl;
      img.alt = heading.textContent ?? "";
      img.loading = "lazy";
      img.style.maxWidth = "100%";
      img.style.maxHeight = "220px";
      img.style.objectFit = "cover";
      img.style.borderRadius = "6px";
      card.append(img);
    }

    list.append(card);
  }
}

async function refreshNews(): Promise<void> {
  try {
    const response = await fetch(seasonUrl("/website/news"), { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (!response.ok) throw new Error("Server unavailable");
    const data = (await response.json()) as PublicNewsResponse;
    if (typeof data !== "object" || data === null || typeof data.enabled !== "boolean") throw new Error("Invalid news");
    newsData = data;
  } catch {
    newsData = null;
  }
  renderNews();
}

for (const id of ["en", "vi"]) element(id).addEventListener("click", () => renderNews());
element("refresh").addEventListener("click", () => void refreshNews());
void refreshNews();
seasonFeedRefreshers.push(() => { void refreshNews(); });
setInterval(() => {
  if (!document.hidden) void refreshNews();
}, 120000);

async function renderPhoneQr(): Promise<void> {
  const wrap = document.getElementById("phone-qr-wrap");
  const img = document.getElementById("phone-qr") as HTMLImageElement | null;
  if (!wrap || !img) return;
  try {
    const answer = await fetch("/api/website/launcher-info", { cache: "no-store", signal: AbortSignal.timeout(10000) });
    if (answer.ok && ((await answer.json()) as { phonePlayAllowed?: unknown }).phonePlayAllowed === false) return;
  } catch {
    // Without an answer the code is shown, as before.
  }
  try {
    const targetUrl = `${location.origin}${location.pathname === "/index.html" ? "/home.html" : location.pathname}`;
    if (new TextEncoder().encode(targetUrl).length > 213) return;
    img.src = renderVietQrSvgDataUrl(targetUrl);
    img.alt = targetUrl;
    wrap.hidden = false;
  } catch {
    wrap.hidden = true;
  }
}
void renderPhoneQr();
