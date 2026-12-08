using System.Collections.Generic;
using AlienRace;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace Avali
{
	// Humanoid Alien Races enforces race apparel restrictions (Avali-only gear,
	// onlyUseRaceRestrictedApparel) in two places: the manual "Wear" order (CanEquip) and the
	// automatic apparel optimizer (a postfix on JobGiver_OptimizeApparel.ApparelScoreGain).
	// On 1.7 the manual check works but pawns still auto-wear restricted apparel once their
	// apparel policy allows it, so the score postfix is not taking effect. This guards the
	// optimizer's result instead: it never hands out a Wear job for apparel the pawn's race
	// can't wear, and it takes off restricted apparel the pawn is already wearing, the same
	// way vanilla removes apparel the policy disallows. Apparel the player forced or that is
	// locked is left alone.
	[StaticConstructorOnStartup]
	public static class ApparelRestrictionPatch
	{
		private static readonly AccessTools.FieldRef<Pawn_MindState, int> NextOptimizeTick =
			AccessTools.FieldRefAccess<Pawn_MindState, int>("nextApparelOptimizeTick");

		static ApparelRestrictionPatch()
		{
			var target = AccessTools.Method(typeof(JobGiver_OptimizeApparel), "TryGiveJob");
			if (target == null)
			{
				Log.Warning("[Avali] Could not find JobGiver_OptimizeApparel.TryGiveJob; race apparel restrictions may not apply to automatic apparel changes.");
				return;
			}
			new Harmony("arekku255.avali.apparelrestriction").Patch(target,
				postfix: new HarmonyMethod(typeof(ApparelRestrictionPatch), nameof(Postfix)));
		}

		public static void Postfix(Pawn pawn, ref Job __result)
		{
			// Same early-outs as vanilla TryGiveJob.
			if (pawn?.apparel == null || pawn.outfits == null || pawn.Faction != Faction.OfPlayer
				|| (pawn.IsMutant && pawn.mutant.Def.disableApparel) || pawn.IsQuestLodger())
			{
				return;
			}

			if (__result != null && __result.def == JobDefOf.Wear
				&& __result.targetA.Thing is Apparel chosen
				&& !RaceRestrictionSettings.CanWear(chosen.def, pawn.def))
			{
				__result = null;
				// Same back-off vanilla uses when it finds nothing to wear.
				NextOptimizeTick(pawn.mindState) = Find.TickManager.TicksGame + Rand.Range(6000, 9000);
			}

			// Vanilla returns a RemoveApparel job before it ever looks for new apparel, so only
			// step in when nothing more urgent was chosen.
			if (__result != null && __result.def != JobDefOf.Wear)
			{
				return;
			}

			// Like vanilla, don't strip vacuum protection while standing in vacuum.
			bool inVacuum = pawn.MapHeld != null && pawn.MapHeld.Biome.inVacuum
				&& pawn.Position.GetVacuum(pawn.MapHeld) >= 0.5f;
			List<Apparel> worn = pawn.apparel.WornApparel;
			for (int i = worn.Count - 1; i >= 0; i--)
			{
				Apparel apparel = worn[i];
				if (inVacuum && apparel.def.equippedStatOffsets.GetStatOffsetFromList(StatDefOf.VacuumResistance) > 0f)
				{
					continue;
				}
				if (!RaceRestrictionSettings.CanWear(apparel.def, pawn.def)
					&& pawn.outfits.forcedHandler.AllowedToAutomaticallyDrop(apparel)
					&& !pawn.apparel.IsLocked(apparel))
				{
					Job remove = JobMaker.MakeJob(JobDefOf.RemoveApparel, apparel);
					remove.haulDroppedApparel = true;
					__result = remove;
					return;
				}
			}
		}
	}
}
