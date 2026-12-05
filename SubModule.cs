using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace LongerCombatStuns
{
    public class SubModule : MBSubModuleBase
    {
        private const string HarmonyId = "com.mod.longercombatstuns";
        private Harmony _harmony;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();

            try
            {
                _harmony = new Harmony(HarmonyId);
                Type weakGameEntityType = AccessTools.TypeByName("TaleWorlds.Engine.WeakGameEntity");

                MethodBase defendMethod = AccessTools.Method(
                    typeof(Mission),
                    "GetDefendCollisionResults",
                    new[]
                    {
                        typeof(Agent),
                        typeof(Agent),
                        typeof(CombatCollisionResult),
                        typeof(int),
                        typeof(bool),
                        typeof(StrikeType),
                        typeof(Agent.UsageDirection),
                        typeof(float),
                        typeof(float),
                        typeof(bool),
                        typeof(bool),
                        typeof(bool),
                        typeof(float).MakeByRefType(),
                        typeof(float).MakeByRefType(),
                        typeof(bool).MakeByRefType()
                    });

                if (defendMethod != null)
                {
                    _harmony.Patch(
                        defendMethod,
                        postfix: new HarmonyMethod(typeof(StunPatches), nameof(StunPatches.GetDefendCollisionResultsPostfix)));
                }

                if (weakGameEntityType != null)
                {
                    MethodBase attackMethod = AccessTools.Method(
                        typeof(Mission),
                        "GetAttackCollisionResults",
                        new[]
                        {
                            typeof(Agent),
                            typeof(Agent),
                            weakGameEntityType,
                            typeof(float),
                            typeof(MissionWeapon).MakeByRefType(),
                            typeof(bool),
                            typeof(bool),
                            typeof(bool),
                            typeof(AttackCollisionData).MakeByRefType(),
                            typeof(WeaponComponentData).MakeByRefType(),
                            typeof(CombatLogData).MakeByRefType()
                        });

                    if (attackMethod != null)
                    {
                        _harmony.Patch(
                            attackMethod,
                            postfix: new HarmonyMethod(typeof(StunPatches), nameof(StunPatches.GetAttackCollisionResultsPostfix)));
                    }
                }

                MethodBase onAgentHitMethod = AccessTools.Method(
                    typeof(Mission),
                    "OnAgentHit",
                    new[]
                    {
                        typeof(Agent),
                        typeof(Agent),
                        typeof(Blow).MakeByRefType(),
                        typeof(AttackCollisionData).MakeByRefType(),
                        typeof(bool),
                        typeof(float)
                    });

                if (onAgentHitMethod != null)
                {
                    _harmony.Patch(
                        onAgentHitMethod,
                        postfix: new HarmonyMethod(typeof(StunPatches), nameof(StunPatches.OnAgentHitPostfix)));
                }

                MethodBase onAiInputSetMethod = AccessTools.Method(
                    typeof(Agent),
                    "OnAIInputSet",
                    new[]
                    {
                        typeof(Agent.EventControlFlag).MakeByRefType(),
                        typeof(Agent.MovementControlFlag).MakeByRefType(),
                        typeof(Vec2).MakeByRefType()
                    });

                if (onAiInputSetMethod != null)
                {
                    _harmony.Patch(
                        onAiInputSetMethod,
                        postfix: new HarmonyMethod(typeof(StunPatches), nameof(StunPatches.OnAIInputSetPostfix)));
                }
            }
            catch (Exception ex)
            {
                Debug.Print($"[LongerCombatStuns] Failed during OnSubModuleLoad: {ex}");
            }
        }

        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            base.OnMissionBehaviorInitialize(mission);
            StunPatches.ResetState();
        }

        protected override void OnSubModuleUnloaded()
        {
            StunPatches.ResetState();
            try
            {
                _harmony?.UnpatchAll(HarmonyId);
            }
            catch
            {
                // Ignore cleanup errors on shutdown
            }
            base.OnSubModuleUnloaded();
        }
    }
}