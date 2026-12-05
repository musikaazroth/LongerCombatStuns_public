using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace LongerCombatStuns
{
    internal static class StunPatches
    {
        private const bool PrintParryDebugMessage = true;
        private const bool ParryRequiresNoShield = true;

        // Longer stun multipliers (bump these up to make stuns longer)
        private const float ParryStunMultiplier = 4.0f;
        private const float KickStunMultiplier = 2.0f;
        private const float BashStunMultiplier = 6.0f;

        // Minimum stun floor (seconds) if vanilla stun starts near 0 on a parry/kick/bash
        private const float MinParryStunSeconds = 4.0f;
        private const float MinKickStunSeconds = 2.0f;
        private const float MinBashStunSeconds = 6f;

        // Delay (in seconds) before an affected agent can raise defense again
        private const float ParryRaiseDefenseDelaySeconds = 4.0f;
        private const float KickRaiseDefenseDelaySeconds = 3f;
        private const float BashRaiseDefenseDelaySeconds = 6f;

        private const Agent.MovementControlFlag AnyDefendFlag =
            Agent.MovementControlFlag.DefendMask | Agent.MovementControlFlag.DefendBlock;

        private static readonly Dictionary<Agent, MissionTime> RaiseDefenseBlockedUntil =
            new Dictionary<Agent, MissionTime>();
        
        private static readonly Dictionary<Agent, EquipmentIndex> SheathedShields =
            new Dictionary<Agent, EquipmentIndex>();

        private static MissionTime _lastCleanupTime = MissionTime.Zero;

        public static void ResetState()
        {
            SheathedShields.Clear();
            RaiseDefenseBlockedUntil.Clear();
            _lastCleanupTime = MissionTime.Zero;
        }

        private static bool IsCombatMissionReady()
        {
            Mission mission = Mission.Current;
            return mission != null && mission.IsLoadingFinished;
        }

        private static bool IsAgentUsable(Agent agent)
        {
            if (agent == null)
            {
                return false;
            }

            try
            {
                return agent.IsActive() && agent.Index >= 0 && agent.Mission != null && agent.IsHuman;
            }
            catch
            {
                return false;
            }
        }

        private static bool HasShieldEquippedOrWielded(Agent agent)
        {
            if (!IsAgentUsable(agent))
            {
                return false;
            }

            try
            {
                MissionWeapon offhand = agent.WieldedOffhandWeapon;
                if (!offhand.IsEmpty && offhand.CurrentUsageItem != null && offhand.CurrentUsageItem.IsShield)
                {
                    return true;
                }

                MissionEquipment equipment = agent.Equipment;
                if (equipment != null)
                {
                    for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                    {
                        MissionWeapon slotWeapon = equipment[i];
                        if (!slotWeapon.IsEmpty && slotWeapon.CurrentUsageItem != null && slotWeapon.CurrentUsageItem.IsShield)
                        {
                            return true;
                        }
                    }
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        private static float ApplyStunExtension(float currentStun, float multiplier, float minFloor)
        {
            float baseValue = currentStun > 0f ? currentStun : minFloor;
            float extended = baseValue * multiplier;
            return extended < minFloor ? minFloor : extended;
        }

        public static void DelayRaisingDefense(Agent target, float seconds)
        {
            if (!IsCombatMissionReady() || !IsAgentUsable(target) || seconds <= 0f)
            {
                return;
            }

            try
            {
                MissionTime blockedUntil = MissionTime.Now + MissionTime.Seconds(seconds);
                if (RaiseDefenseBlockedUntil.TryGetValue(target, out MissionTime existing) && existing > blockedUntil)
                {
                    return;
                }

                RaiseDefenseBlockedUntil[target] = blockedUntil;
                StripDefenseFlags(target);
            }
            catch
            {
                // Avoid crashing combat on edge-case agent states
            }
        }

        public static bool IsRaisingDefenseDelayed(Agent agent)
        {
            if (!IsCombatMissionReady() || !IsAgentUsable(agent))
            {
                return false;
            }

            try
            {
                if (!RaiseDefenseBlockedUntil.TryGetValue(agent, out MissionTime blockedUntil))
                {
                    return false;
                }

                if (MissionTime.Now >= blockedUntil)
                {
                    RaiseDefenseBlockedUntil.Remove(agent);
                    return false;
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void EnforceDefenseDelays()
        {
            if (!IsCombatMissionReady() || RaiseDefenseBlockedUntil.Count == 0) return;

            List<Agent> agents = new List<Agent>(RaiseDefenseBlockedUntil.Keys);
            foreach (Agent agent in agents)
            {
                bool usable = IsAgentUsable(agent);
                bool expired = !usable || MissionTime.Now >= RaiseDefenseBlockedUntil[agent];

                if (expired)
                {
                    RaiseDefenseBlockedUntil.Remove(agent);
                    if (usable)
                    {
                        if (SheathedShields.TryGetValue(agent, out EquipmentIndex slot))
                        {
                            agent.TryToWieldWeaponInSlot(slot, Agent.WeaponWieldActionType.WithAnimation, false);
                        }
                        if (agent.IsAIControlled) agent.UpdateAgentProperties();
                    }
                    SheathedShields.Remove(agent);
                    continue;
                }

                StripDefenseFlags(agent);

                EquipmentIndex offhand = agent.GetOffhandWieldedItemIndex();
                if (offhand != EquipmentIndex.None &&
                    agent.WieldedOffhandWeapon.CurrentUsageItem?.IsShield == true)
                {
                    SheathedShields[agent] = offhand;
                    agent.TryToSheathWeaponInHand(Agent.HandIndex.OffHand, Agent.WeaponWieldActionType.Instant);
                }

                if (agent.IsAIControlled)
                {
                    agent.AgentDrivenProperties.AIBlockOnDecideAbility = 0f;
                    agent.AgentDrivenProperties.AIParryOnDecideAbility = 0f;
                    agent.AgentDrivenProperties.AiDefendWithShieldDecisionChanceValue = 0f;
                    agent.UpdateCustomDrivenProperties();
                }
            }
        }

        public static void TickCleanup()
        {
            if (RaiseDefenseBlockedUntil.Count == 0)
            {
                return;
            }

            MissionTime now = MissionTime.Now;
            if ((now - _lastCleanupTime).ToSeconds < 0.5)
            {
                return;
            }
            _lastCleanupTime = now;

            List<Agent> expired = null;
            foreach (KeyValuePair<Agent, MissionTime> pair in RaiseDefenseBlockedUntil)
            {
                if (!IsAgentUsable(pair.Key) || now >= pair.Value)
                {
                    if (expired == null)
                    {
                        expired = new List<Agent>();
                    }
                    expired.Add(pair.Key);
                }
            }

            if (expired != null)
            {
                for (int i = 0; i < expired.Count; i++)
                {
                    RaiseDefenseBlockedUntil.Remove(expired[i]);
                }
            }
        }

        private static void StripDefenseFlags(Agent agent)
        {
            if (!IsAgentUsable(agent))
            {
                return;
            }

            try
            {
                Agent.MovementControlFlag current = agent.MovementFlags;
                if ((current & AnyDefendFlag) != 0)
                {
                    agent.MovementFlags = current & ~AnyDefendFlag;
                }
            }
            catch
            {
                // Ignore if native agent flags are not writable at this instant
            }
        }

        public static void GetDefendCollisionResultsPostfix(
            Agent attackerAgent,
            Agent defenderAgent,
            bool attackIsParried,
            ref float attackerStunPeriod)
        {
            if (!IsCombatMissionReady() || !attackIsParried)
            {
                return;
            }

            if (ParryRequiresNoShield && HasShieldEquippedOrWielded(defenderAgent))
            {
                return;
            }

            attackerStunPeriod = ApplyStunExtension(
                attackerStunPeriod,
                ParryStunMultiplier,
                MinParryStunSeconds);

            DelayRaisingDefense(attackerAgent, ParryRaiseDefenseDelaySeconds);

            if (PrintParryDebugMessage && IsAgentUsable(defenderAgent) && defenderAgent == Agent.Main)
            {
                string victimName = attackerAgent?.Name ?? "Enemy";
                InformationManager.DisplayMessage(
                    new InformationMessage(
                        $"[Parry] You parried {victimName} | Stun: {attackerStunPeriod:0.00}s | DefDelay: {ParryRaiseDefenseDelaySeconds:0.00}s",
                        Colors.Cyan));
            }
        }

        public static void GetAttackCollisionResultsPostfix(
            in MissionWeapon attackerWeapon,
            ref AttackCollisionData attackCollisionData)
        {
            if (!IsCombatMissionReady() || !attackCollisionData.IsAlternativeAttack)
            {
                return;
            }

            bool isKick = attackerWeapon.IsEmpty;
            float mult = isKick ? KickStunMultiplier : BashStunMultiplier;
            float minFloor = isKick ? MinKickStunSeconds : MinBashStunSeconds;

            attackCollisionData.DefenderStunPeriod = ApplyStunExtension(
                attackCollisionData.DefenderStunPeriod,
                mult,
                minFloor);
        }

        public static void OnAgentHitPostfix(
            Agent affectedAgent,
            Agent affectorAgent,
            in Blow b,
            in AttackCollisionData collisionData)
        {
            if (!IsCombatMissionReady() || !IsAgentUsable(affectedAgent) || !IsAgentUsable(affectorAgent))
            {
                return;
            }

            if (collisionData.IsAlternativeAttack || b.NoIgnore)
            {
                bool isKick = affectorAgent.WieldedWeapon.IsEmpty;
                float delay = isKick ? KickRaiseDefenseDelaySeconds : BashRaiseDefenseDelaySeconds;
                DelayRaisingDefense(affectedAgent, delay);
            }
        }
    }
}