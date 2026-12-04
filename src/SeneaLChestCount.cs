// SeneaL Chest Count: SeneaL UI zeigt beim Craften und Bauen "have" ohne die Truhen, die Path of Valheiman freigibt.
//
// Ursache (per Cecil belegt, SeneaL UI 1.2.10, Path of Valheiman 6.0.16):
// - PoV 6.0.16 gibt Truhen je Rezept bzw. Bauteil frei: PassiveTree.CraftAttributes.ChestsFor(Recipe/Piece) prueft
//   neben dem alten Talent CraftFromChests (Stat 219) die neuen Teil-Talente ChestsBuilding (637),
//   ChestsWeapons/ChestsArmor (638/639) und ChestsAmmo/ChestsCooking/ChestsBrewing (640-642).
// - SeneaL UI fragt nur Stat 219 ab (SeneaLUI.Mods.Pov.Gauge -> ChestsLocked). Ohne 219 haelt es die Truhen fuer
//   gesperrt: Stock.CraftOn/BuildOn = false. Dann laesst es PoVs eigene Truhen-Pruefung
//   (Conveniences.Player_HaveRequirementItems, Player_HaveRequirements_Piece) eingehaengt, zaehlt in Stock.Count
//   aber nur Inventar und Rucksack.
// - Folge: Die Pruefung (PoV: CountEverywhere = Inventar.CountItems + Truhen) gelingt, die Anzeige
//   (CraftView.TickRequirements, CraftView.Reason, BuildInfoView.Tick -> Stock.Count(..., -1)) zeigt "have 0".
//
// Fix: Postfix auf SeneaLUI.Core.Stock.Count (nur quality < 0, das ist die Anzeige; SeneaLs eigene Pruefung fragt
// je Qualitaet ab) und auf Stock.FromChests (Truhen-Symbol am Chip). Er greift nur, wenn
// - SeneaL die Truhen gerade nicht selbst zaehlt (Stock.On, Stock.CraftyWins, Stock.PovWins alle false),
// - PoVs Truhen-Pruefung auf Player.HaveRequirementItems bzw. Player.HaveRequirements(Piece, mode) eingehaengt ist,
// - PoV die Truhen fuer dieses Rezept/Bauteil freigibt und Truhen in Reichweite sind (dieselben Bedingungen wie
//   PoVs Prefix: ChestsFor, Chests, None).
// Dann kommt zur Anzeige dazu, was PoVs Pruefung ueber das rohe Inventar hinaus zaehlt (Truhen und PoV-Taschen).
// Den Rezept-Kontext setzen Prefix/Finalizer auf CraftView.TickRequirements und CraftView.Reason. Beim Bauen
// (BuildInfoView) nimmt PoV das gewaehlte Bauteil selbst (CraftAttributes.ChestsNow).
// Die Anzeige laeuft in SeneaLs Postfixes auf InventoryGui.Update und Hud.Update, also ausserhalb des
// CraftingContext von AdventureBackpacks: CountItems enthaelt dort den Rucksack nicht, SeneaL zaehlt ihn selbst
// (Stock.Pack). Darum wird nichts doppelt gezaehlt.
// Fremde Mods bleiben unveraendert. Ohne SeneaL UI oder Path of Valheiman tut das Plugin nichts.
// Nur fuer Spieler (der Server zeichnet nichts).
// Gebaut mit csc (.NET Framework 4, C# 5): Tools\SeneaLChestCount\Build-SeneaLChestCount.ps1
using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace Senfdeckel.SeneaLChestCount
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency(SeneaLGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(PovGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class SeneaLChestCountPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "senfdeckel.senealchestcount";
        public const string PluginName = "SeneaL Chest Count";
        public const string PluginVersion = "1.0.0";
        const string SeneaLGuid = "seneaL.valheim.ui";
        const string PovGuid = "treextr.pathofvalheiman";

        static ManualLogSource log;

        // SeneaL UI
        static Func<bool> sOn, sCrafty, sPovWins, sBuild;
        // Path of Valheiman
        static Func<Player, List<Container>> pChests;
        static Func<List<Container>, bool> pNone;
        static Func<Player, string, List<Container>, int> pEverywhere;
        static Func<Recipe, bool> pForRecipe;
        static Func<Player, bool?, bool> pNow;
        static MethodBase checkCraft, checkBuild;
        static Type povCraftPatch, povBuildPatch;

        // Rezept der SeneaL-Anzeige, die gerade zaehlt (TickRequirements, Reason)
        static Recipe ctxRecipe;
        static bool ctxSet;

        // Ergebnis je Material, gilt fuer einen Frame und einen Kontext
        static readonly int[] Zero = new int[2];
        static readonly Dictionary<string, int[]> cache = new Dictionary<string, int[]>();
        static int cacheFrame = -1;
        static Recipe cacheRecipe;
        static bool cacheSet, cacheBuild;

        // Ist PoVs Pruefung eingehaengt? (alle 60 Frames neu)
        static int gateFrame;
        static bool gateKnown, gateCraft, gateBuild;

        static int shown;
        static bool failed;

        void Awake()
        {
            log = Logger;
            if (!Chainloader.PluginInfos.ContainsKey(SeneaLGuid) || !Chainloader.PluginInfos.ContainsKey(PovGuid))
            {
                Logger.LogInfo("SeneaL UI oder Path of Valheiman ist nicht geladen, nichts zu tun.");
                return;
            }
            Type stock = AccessTools.TypeByName("SeneaLUI.Core.Stock");
            Type craftView = AccessTools.TypeByName("SeneaLUI.Inv.CraftView");
            Type conv = AccessTools.TypeByName("PassiveTree.Conveniences");
            Type attrs = AccessTools.TypeByName("PassiveTree.CraftAttributes");
            string missing = "";
            if (stock == null) missing += " SeneaLUI.Core.Stock";
            if (craftView == null) missing += " SeneaLUI.Inv.CraftView";
            if (conv == null) missing += " PassiveTree.Conveniences";
            if (attrs == null) missing += " PassiveTree.CraftAttributes";
            if (missing.Length > 0)
            {
                Logger.LogWarning("Ein Mod hat sich geaendert, es fehlt:" + missing + ". Fix nicht aktiv.");
                return;
            }

            sOn = Getter(stock, "On", ref missing);
            sCrafty = Getter(stock, "CraftyWins", ref missing);
            sPovWins = Getter(stock, "PovWins", ref missing);
            FieldInfo fBuild = AccessTools.Field(stock, "Build");
            if (fBuild == null || !fBuild.IsStatic || fBuild.FieldType != typeof(bool)) missing += " Stock.Build";
            else sBuild = Expression.Lambda<Func<bool>>(Expression.Field(null, fBuild)).Compile();
            MethodInfo mCount = AccessTools.Method(stock, "Count", new[] { typeof(Player), typeof(string), typeof(int) });
            if (mCount == null || mCount.ReturnType != typeof(int)) missing += " Stock.Count";
            MethodInfo mFrom = AccessTools.Method(stock, "FromChests", new[] { typeof(Player), typeof(string) });
            if (mFrom == null || mFrom.ReturnType != typeof(int)) missing += " Stock.FromChests";
            MethodInfo mTick = AccessTools.Method(craftView, "TickRequirements");
            if (!RecipeAt2(mTick)) missing += " CraftView.TickRequirements";
            MethodInfo mReason = AccessTools.Method(craftView, "Reason");
            if (!RecipeAt2(mReason)) missing += " CraftView.Reason";

            pChests = Bind<Func<Player, List<Container>>>(conv, "Chests", new[] { typeof(Player) }, ref missing);
            pNone = Bind<Func<List<Container>, bool>>(conv, "None", new[] { typeof(List<Container>) }, ref missing);
            pEverywhere = Bind<Func<Player, string, List<Container>, int>>(conv, "CountEverywhere",
                new[] { typeof(Player), typeof(string), typeof(List<Container>) }, ref missing);
            pForRecipe = Bind<Func<Recipe, bool>>(attrs, "ChestsFor", new[] { typeof(Recipe) }, ref missing);
            pNow = Bind<Func<Player, bool?, bool>>(attrs, "ChestsNow", new[] { typeof(Player), typeof(bool?) }, ref missing);

            povCraftPatch = AccessTools.Inner(conv, "Player_HaveRequirementItems");
            if (povCraftPatch == null) missing += " Conveniences.Player_HaveRequirementItems";
            povBuildPatch = AccessTools.Inner(conv, "Player_HaveRequirements_Piece");
            if (povBuildPatch == null) missing += " Conveniences.Player_HaveRequirements_Piece";
            checkCraft = AccessTools.Method(typeof(Player), "HaveRequirementItems",
                new[] { typeof(Recipe), typeof(bool), typeof(int), typeof(int) });
            if (checkCraft == null) missing += " Player.HaveRequirementItems";
            checkBuild = AccessTools.Method(typeof(Player), "HaveRequirements",
                new[] { typeof(Piece), typeof(Player.RequirementMode) });
            if (checkBuild == null) missing += " Player.HaveRequirements(Piece)";

            if (missing.Length > 0)
            {
                Logger.LogWarning("Ein Mod hat sich geaendert, es fehlt:" + missing + ". Fix nicht aktiv.");
                return;
            }

            var harmony = new Harmony(PluginGuid);
            Type me = typeof(SeneaLChestCountPlugin);
            harmony.Patch(mCount, postfix: new HarmonyMethod(me, "CountPostfix"));
            harmony.Patch(mFrom, postfix: new HarmonyMethod(me, "FromChestsPostfix"));
            harmony.Patch(mTick, prefix: new HarmonyMethod(me, "RecipePrefix"), finalizer: new HarmonyMethod(me, "RecipeFinalizer"));
            harmony.Patch(mReason, prefix: new HarmonyMethod(me, "RecipePrefix"), finalizer: new HarmonyMethod(me, "RecipeFinalizer"));
            Logger.LogInfo("Aktiv: SeneaL UI " + Version(SeneaLGuid) + " zeigt beim Craften und Bauen auch das Material aus Truhen, " +
                           "die Path of Valheiman " + Version(PovGuid) + " freigibt, solange SeneaL die Truhen nicht selbst zaehlt.");
        }

        static string Version(string guid)
        {
            PluginInfo pi;
            return Chainloader.PluginInfos.TryGetValue(guid, out pi) && pi.Metadata != null ? pi.Metadata.Version.ToString() : "?";
        }

        static bool RecipeAt2(MethodInfo m)
        {
            if (m == null) return false;
            ParameterInfo[] ps = m.GetParameters();
            return ps.Length > 2 && ps[2].ParameterType == typeof(Recipe);
        }

        static Func<bool> Getter(Type t, string prop, ref string missing)
        {
            MethodInfo g = AccessTools.PropertyGetter(t, prop);
            if (g == null || !g.IsStatic || g.ReturnType != typeof(bool))
            {
                missing += " Stock." + prop;
                return null;
            }
            return (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), g);
        }

        static T Bind<T>(Type t, string name, Type[] args, ref string missing) where T : class
        {
            MethodInfo m = AccessTools.Method(t, name, args);
            if (m == null || !m.IsStatic)
            {
                missing += " " + t.Name + "." + name;
                return null;
            }
            try { return Delegate.CreateDelegate(typeof(T), m) as T; }
            catch (Exception)
            {
                missing += " " + t.Name + "." + name + " (Signatur)";
                return null;
            }
        }

        // SeneaL: CraftView.TickRequirements(Player, CraftingStation, Recipe, ...) und Reason(Row, CraftingStation, Recipe, ...)
        static void RecipePrefix(Recipe __2)
        {
            ctxRecipe = __2;
            ctxSet = true;
        }

        static void RecipeFinalizer()
        {
            ctxRecipe = null;
            ctxSet = false;
        }

        // Stock.Count(Player, string name, int quality): quality < 0 ist die Anzeige.
        static void CountPostfix(Player __0, string __1, int __2, ref int __result)
        {
            if (__2 >= 0 || failed) return;
            int[] v = Lookup(__0, __1);
            if (v != null) __result += v[0];
        }

        // Stock.FromChests(Player, string name): Truhen-Anteil, schaltet am Chip das Truhen-Symbol ein.
        static void FromChestsPostfix(Player __0, string __1, ref int __result)
        {
            if (failed) return;
            int[] v = Lookup(__0, __1);
            if (v != null && v[1] > __result) __result = v[1];
        }

        static int[] Lookup(Player p, string name)
        {
            if (name == null || (object)p == null || p != Player.m_localPlayer) return null;
            try
            {
                // Zaehlt SeneaL selbst (eigene Truhen, AzuCraftyBoxes oder PoV ueber [Mods] PovChests = false), ist nichts zu tun.
                if (sOn() || sCrafty() || sPovWins()) return null;
                bool build = sBuild();
                Recipe recipe = ctxSet ? ctxRecipe : null;
                int frame = Time.frameCount;
                if (frame != cacheFrame || (object)recipe != (object)cacheRecipe || ctxSet != cacheSet || build != cacheBuild)
                {
                    cache.Clear();
                    cacheFrame = frame;
                    cacheRecipe = recipe;
                    cacheSet = ctxSet;
                    cacheBuild = build;
                }
                int[] v;
                if (!cache.TryGetValue(name, out v))
                {
                    v = Compute(p, name, recipe, build);
                    cache[name] = v;
                }
                return v;
            }
            catch (Exception e)
            {
                failed = true;
                log.LogWarning("Fehler beim Zaehlen, Fix fuer diese Sitzung abgeschaltet: " + e.GetType().Name + ": " + e.Message);
                return null;
            }
        }

        // [0] = was PoVs Pruefung ueber das rohe Inventar hinaus zaehlt (Truhen und PoV-Taschen), [1] = nur Truhen.
        static int[] Compute(Player p, string name, Recipe recipe, bool build)
        {
            Gates();
            if (build ? !gateBuild : !gateCraft) return Zero;
            bool allowed;
            if (ctxSet && !build) allowed = (object)recipe != null && recipe != null && pForRecipe(recipe);
            else allowed = pNow(p, build ? (bool?)false : (bool?)true);
            if (!allowed) return Zero;
            List<Container> chests = pChests(p);
            if (chests == null || pNone(chests)) return Zero; // PoV faellt dann auf die normale Pruefung zurueck
            int total = pEverywhere(p, name, chests);
            Inventory inv = p.GetInventory();
            if (inv == null) return Zero;
            int counted = inv.CountItems(name, -1, true);
            int raw = Raw(inv, name);
            int[] v = new int[] { Math.Max(0, total - raw), Math.Max(0, total - counted) };
            if (v[0] > 0 && shown < 3)
            {
                shown++;
                log.LogInfo("Anzeige ergaenzt (" + (build ? "Bauen" : "Craften" + (recipe != null ? " " + recipe.name : "")) + "): " +
                            name + " +" + v[0] + " (davon Truhen " + v[1] + ")" + (shown == 3 ? ", weitere ohne Meldung." : "."));
            }
            return v;
        }

        // Dasselbe Inventar, das SeneaL selbst zaehlt (Stock.Own/Mine1): Name gleich, Weltstufe passt.
        static int Raw(Inventory inv, string name)
        {
            int wl = Game.m_worldLevel;
            int n = 0;
            List<ItemDrop.ItemData> items = inv.GetAllItems();
            for (int i = 0; i < items.Count; i++)
            {
                ItemDrop.ItemData it = items[i];
                if (it != null && it.m_shared != null && it.m_shared.m_name == name && it.m_worldLevel >= wl) n += it.m_stack;
            }
            return n;
        }

        static void Gates()
        {
            int f = Time.frameCount;
            if (gateKnown && f >= gateFrame && f - gateFrame < 60) return;
            gateKnown = true;
            gateFrame = f;
            gateCraft = HasPrefix(checkCraft, povCraftPatch);
            gateBuild = HasPrefix(checkBuild, povBuildPatch);
        }

        static bool HasPrefix(MethodBase m, Type owner)
        {
            Patches info = Harmony.GetPatchInfo(m);
            if (info == null) return false;
            foreach (Patch x in info.Prefixes)
                if (x.PatchMethod != null && x.PatchMethod.DeclaringType == owner) return true;
            return false;
        }
    }
}
