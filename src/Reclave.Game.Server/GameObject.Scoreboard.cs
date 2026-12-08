using System.Globalization;
using Reclave.Engine;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

public sealed partial class GameObject
{
    private RegistryNode? _campaignScoreboard;
    private int _campaignResultSequence;

    /// <summary>GC10049F75: итог и страницы только фактически выданных наград.</summary>
    private void BuildCampaignScoreboard()
    {
        if (Campaign is not { } campaign || _mission is not { } mission) { return; }
        var won = LevelResult == 1;
        var frenzy = !won && MissionFlag("NEVERFAIL");
        var maximum = Math.Max(0, State.CoinLimit);
        // Decision 27: the mission total is the shared purse itself, once - not a
        // sum over heroes (that was ReviewV7 W7-4's per-hero clamp, now superseded).
        var collected = Math.Clamp(PartyCoins, 0, maximum);
        var old = campaign.Result(mission.Key);
        var improvement = Math.Max(0, collected - old.Best);
        IReadOnlyList<CampaignAward> awards = [];
        if (won)
        {
            CaptureCampaignEquipment();
            awards = campaign.Win(mission, collected, maximum, _campaignSpecialAwards);
        }
        else if (frenzy) { campaign.RecordFrenzy(mission, collected, maximum); }
        else { campaign.RecordFailure(mission.Key, maximum); }

        var board = new RegistryNode("SCOREBOARD", "");
        board.SetValue("SEQUENCE", Number(++_campaignResultSequence));
        board.SetValue("CHALLENGE", mission.Key);
        board.SetValue("SCOREBOARDMODE", won ? "1" : "0");
        board.SetValue("SAVE", won || frenzy ? "1" : "0");
        board.SetValue("VIDEO", campaign.Definition.Campaign(campaign.Name)?.GetValue(won ? "VIDEO_WIN" : "VIDEO_LOSE") ?? "");
        var first = Page(board, 0, IsSurvival ? won ? "§LGAME_SV_VICTORY" : "§LGAME_ROUNDEND_DEFEAT"
            : won ? "§LGAME_CAMP_MISSIONCOMPLETE" : frenzy
                ? Parameter(CampaignEnemyKills == 1 ? "§LGAME_CAMP_FRENZY_S" : "§LGAME_CAMP_FRENZY", CampaignEnemyKills)
                : "§LGAME_CAMP_MISSIONFAIL");
        if (IsSurvival)
        { first.SetValue("TEXT0", !won && LevelResultReason.Length > 0 ? LevelResultReason
            : Parameter(won ? "§LGAME_CAMP_SV_ROUNDEND2" : SurvivalDefeated == 1 ? "§LGAME_CAMP_SV_ROUNDEND1_S" : "§LGAME_CAMP_SV_ROUNDEND1", SurvivalDefeated)); }
        else if (frenzy)
        { first.SetValue("TEXT0", improvement > 0 ? Parameter("§LGAME_CAMP_AWARDPOOLGOLD", improvement) : "§LGAME_CAMP_NOPOOLGOLD"); }
        else if (!won) { first.SetValue("TEXT0", LevelResultReason.Length > 0 ? LevelResultReason : "§LGAME_CAMP_DIED"); }

        if (won)
        {
            var goldAward = awards.Sum(a => (long)a.Gold);
            var spent = 0L;
            HashSet<string> shownItems = new(StringComparer.OrdinalIgnoreCase);
            foreach (var award in awards)
            {
                switch (award.Kind)
                {
                    case "challenge":
                        var challenge = campaign.Definition.Challenge(award.Target)!;
                        var page = Page(board, 1, "§LGAME_CAMP_CONGRATS");
                        page.SetValue("TEXT0", "§LGAME_CAMP_AWARDMISSION");
                        page.SetValue("TEXT1", Parameter("§LGAME_CAMP_MISSIONNAME", "§LCHALLENGE_" + award.Target));
                        var location = challenge.GetValue("LOCATION") ?? "";
                        page.SetValue("TEXT2", Parameter("§LGAME_CAMP_MISSIONLOC", "§LLOCATION_" + location));
                        page.SetValue("SURFACE", campaign.Definition.Location(location)?.GetValue("ICONSURFACE") ?? "");
                        break;
                    case "item" when shownItems.Add(award.Item):
                        if (Equipment.Item(award.Item) is not { } item)
                        { World.Log?.Invoke($"Нет предмета награды '{award.Item}' для табло."); break; }
                        var itemPage = Page(board, 2, "§LGAME_CAMP_CONGRATS");
                        itemPage.SetValue("TEXT0", Parameter("§LGAME_CAMP_AWARDITEM", item.Price));
                        itemPage.SetValue("TEXT1", item.Name);
                        itemPage.SetValue("TEXT2", item.Description);
                        // GC10049F75: поле+356 предмета — исходный AI_TYPE, не числовой ITEMTYPE.
                        var itemTemplate = new RegistryNode("", ""); itemTemplate.SetValue("CLASSNAME", award.Item);
                        itemPage.SetValue("ITEM_TYPE", World.Files.RpgTemplates.Evaluate(itemTemplate).GetValue("AI_TYPE") ?? "");
                        SetScoreboardModel(itemPage, item.Model);
                        SetScoreboardAnimation(itemPage);
                        spent += item.Price;
                        break;
                    case "character":
                        var hero = Page(board, 3, "§LGAME_CAMP_CONGRATS");
                        hero.SetValue("TEXT0", "§LGAME_CAMP_AWARDCHARACTER");
                        hero.SetValue("TEXT1", "§LCHAR_" + award.Target);
                        var template = "player_" + award.Target;
                        if (World.Files.Templates.Find(template) is not null)
                        {
                            var request = new RegistryNode("", ""); request.SetValue("CLASSNAME", template);
                            SetScoreboardModel(hero, World.Files.Templates.Evaluate(request).GetValue("MODEL") ?? "");
                        }
                        SetScoreboardAnimation(hero);
                        break;
                    case "special" when award.Target.Equals("unlockdarkcampaign", StringComparison.OrdinalIgnoreCase):
                        var dark = Page(board, 1, "§LGAME_CAMP_CONGRATS");
                        dark.SetValue("TEXT0", "§LGAME_CAMP_UNLOCKDARK"); dark.SetValue("SURFACE", "GUI_Ic2_Vatar");
                        var next = Page(board, 1, "§LGAME_CAMP_CONGRATS");
                        next.SetValue("TEXT0", "§LGAME_CAMP_UNLOCKDARK3"); next.SetValue("SURFACE", "GUI_Ic2_Zuranas");
                        break;
                }
            }
            if (maximum > 0)
            { first.SetValue("TEXT0", old.Best > 0 ? Parameter("§LGAME_CAMP_AWARDGOLD2", collected, maximum, old.Best) : Parameter("§LGAME_CAMP_AWARDGOLD", collected, maximum)); }
            first.SetValue("TEXT1", improvement > 0 ? Parameter("§LGAME_CAMP_AWARDPOOLGOLD", improvement) : "§LGAME_CAMP_NOPOOLGOLD");
            if (goldAward - spent > 0)
            {
                first.SetValue("TEXT2", "§LAWARD_GOLD_" + mission.Key);
                first.SetValue("TEXT3", Parameter("§LGAME_CAMP_AWARDMISSIONGOLD", goldAward - spent));
            }
            else { first.SetValue("SURFACE", "GUI_Icon_GoldAward"); }
        }
        AddCoopStatsPage(board);
        _campaignScoreboard = board;
    }

    private void SetScoreboardModel(RegistryNode page, string model)
    {
        if (model.Length == 0) { return; }
        page.SetValue("MODEL", model);
        page.SetValue("RES_MODEL", Number(World.Resources.Model(model)));
    }

    private void SetScoreboardAnimation(RegistryNode page)
    {
        // GC10049F75: одинаковый исходный ресурс для предмета и нового героя.
        page.SetValue("ANIM", @"Main\Default");
        page.SetValue("RES_ANIM", Number(World.Resources.GetOrAdd(@"ANM:Main\Default")));
        page.SetValue("ANIM_SEQ", "0");
    }

    private static RegistryNode Page(RegistryNode board, int type, string title)
    {
        var page = new RegistryNode("PAGE", "");
        page.SetValue("TYPE", Number(type)); page.SetValue("TITLE", title);
        board.Add(page);
        return page;
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Parameter(string text, params object[] values) => text
        + string.Concat(values.Select((value, index) => "§p" + Number(index) + Convert.ToString(value, CultureInfo.InvariantCulture))) + "§pq";
}
