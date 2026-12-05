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

        // Stun multipliers
        private const float ParryStunMultiplier = 2.0f;
        private const float KickStunMultiplier = 2.0f;
        private const float BashStunMultiplier = 2.0f;

        // Delay (in seconds) before an agent can raise defense again
        private const float ParryRaiseDefenseDelaySeconds = 10.0f;
        private const float KickRaiseDefenseDelaySeconds = 10.0f;
        private const float BashRaiseDefenseDelaySeconds = 10.0f;

        private const Agent.MovementControlFlag AnyDefendFlag =
            Agent.MovementControlFlag.DefendMask | Agent.MovementControlFlag.DefendBlock;

        private static readonly Dictionary<Agent, MissionTime> RaiseDefenseBlockedUntil =
            new Dictionary<Agent, MissionTime>();

        private static MissionTime _lastCleanupTime = MissionTime.Zero;

        public static void ResetState()
        {
            RaiseDefenseBlockedUntil.Clear();
            _lastCleanupTime = MissionTime.Zero;
        }

        private static bool IsAgentUsable(Agent agent)
        {
            if (agent == null)
            {
                return false;
            }

            try
            {
                return agent.IsActive() && agent.Index >= 0 && agent.Mission != null;
            }
            catch
            {
                return false;
            }
        }

        public static void DelayRaisingDefense(Agent target, float seconds)
        {
            if (!IsAgentUsable(target) || seconds <= 0f)
            {
                return;
            }

            try
            {
                CleanupExpiredIfNeeded();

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
            if (!IsAgentUsable(agent))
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

        private static void CleanupExpiredIfNeeded()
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

        public static void OnAIInputSetPostfix(
            Agent __instance,
            ref Agent.MovementControlFlag movementFlag)
        {
            if (IsRaisingDefenseDelayed(__instance))
            {
                movementFlag &= ~AnyDefendFlag;
            }
        }

        public static void GetDefendCollisionResultsPostfix(
            Agent attackerAgent,
            Agent defenderAgent,
            bool attackIsParried,
            ref float attackerStunPeriod)
        {
            if (!attackIsParried)
            {
                return;
            }

            if (attackerStunPeriod > 0f)
            {
                attackerStunPeriod *= ParryStunMultiplier;
            }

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
            if (attackCollisionData.IsAlternativeAttack && attackCollisionData.DefenderStunPeriod > 0f)
            {
                bool isKick = attackerWeapon.IsEmpty;
                attackCollisionData.DefenderStunPeriod *= isKick
                    ? KickStunMultiplier
                    : BashStunMultiplier;
            }
        }

        public static void OnAgentHitPostfix(
            Agent affectedAgent,
            Agent affectorAgent,
            in Blow b,
            in AttackCollisionData collisionData)
        {
            if (!IsAgentUsable(affectedAgent) || !IsAgentUsable(affectorAgent))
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