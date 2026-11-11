using System.Collections.Generic;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Morale;
using static WareFlow.Sim.Config.Staff;

namespace WareFlow.Sim.UiModel
{
    /// <summary>What a person's panel says about how they are holding up (MoraleSystem), and the offers that keep them.</summary>
    public sealed class MoraleView
    {
        /// <summary>An Expert on the floor, for good: the people who may leave (MoraleSystem.Counts).</summary>
        public bool expert;
        public int strain;
        public int threshold;
        /// <summary>"Holding up well", or how strained and by what.</summary>
        public string text;
        public Tone tone;
        /// <summary>They have handed in their notice: when they go, and the offers that keep them.</summary>
        public bool notice;
        public string noticeText;
        public string restLabel;
        public string restHint;
        public string raiseLabel;
        public string raiseHint;
        /// <summary>On a rest day: until when (null otherwise).</summary>
        public string restText;
        /// <summary>Raises given to keep them, per hour before the premium (0 for none).</summary>
        public double raise;
    }

    /// <summary>
    /// The morale lines of the person panel (MoraleSystem), a view of its own: the person view the tests compare with the
    /// original game's stays as it was.
    /// </summary>
    public static class MoraleViews
    {
        static string Join(List<string> parts) => parts.Count <= 1 ? (parts.Count == 1 ? parts[0] : "") : $"{string.Join(", ", parts.GetRange(0, parts.Count - 1))} and {parts[parts.Count - 1]}";

        public static MoraleView Of(GameState s, string id)
        {
            var m = s.staff?[id];
            if (m == null) return null;
            var v = new MoraleView
            {
                expert = MoraleSystem.Counts(m),
                strain = m.strain ?? 0,
                threshold = MoraleSystem.Threshold(m),
                raise = m.raise ?? 0,
                tone = Tone.good,
            };
            var reasons = MoraleSystem.Reasons(s);
            if (v.strain > 0)
            {
                v.text = $"Strained {v.strain} of {v.threshold}{(reasons.Count > 0 ? $": {Join(reasons)}" : "")}. At {v.threshold} they hand in their notice; a breakroom, an operations manager and room in the car park ease them.";
                v.tone = v.strain >= v.threshold - 1 ? Tone.bad : Tone.warn;
            }
            else if (v.expert) v.text = reasons.Count > 0 ? $"Holding up for now, though {Join(reasons)} would wear an Expert down over a few shifts." : "Holding up well.";
            if (m.noticeUntil != null)
            {
                string shift = SHIFT_BY_ID[m.shift].label.ToLowerInvariant();
                double perDay = JsMath.Round(MORALE.raise * SHIFT_BY_ID[m.shift].premium * 8);
                v.notice = true;
                v.tone = Tone.bad;
                v.noticeText = $"{m.name} hands in their notice: they leave at the end of their shift {MoraleSystem.When(s, m.noticeUntil.Value)} unless you keep them.";
                v.restLabel = "Give a rest day";
                v.restHint = $"Free; they take the {shift} shift from {MoraleSystem.When(s, MoraleSystem.NextStart(s, m.shift))} off and the crew runs a person short";
                v.raiseLabel = $"Give a raise · +${Js.S(MORALE.raise)}/h";
                v.raiseHint = $"About ${Js.S(perDay)} a day more; it takes longer to wear them down again";
            }
            if (WarningSystem.Away(s, m) && m.off == StaffOff.rest) v.restText = $"On a rest day until {MoraleSystem.When(s, m.offUntil.Value)}.";
            else if (WarningSystem.OffBooked(s, m) && m.off == StaffOff.rest && m.offFrom != null) v.restText = $"A rest day booked: the shift from {MoraleSystem.When(s, m.offFrom.Value)} off.";
            return v;
        }
    }
}
