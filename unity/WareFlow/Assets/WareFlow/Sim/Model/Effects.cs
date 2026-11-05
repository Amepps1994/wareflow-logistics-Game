namespace WareFlow.Sim
{
    /// <summary>Transient effects the simulation emits for the UI and audio (never saved).</summary>
    public abstract class SimEffect
    {
        public abstract string type { get; }
    }

    public sealed class ToastEffect : SimEffect
    {
        public override string type => "toast";
        public NotificationSeverity severity;
        public string title;
        public string body;
        public EntityRef entity;
        public NotificationLink? link;
        /// <summary>Set when it comes from a site that is not on screen.</summary>
        public string siteId;
    }

    public enum FloatTone { good, bad, info }

    public sealed class FloatEffect : SimEffect
    {
        public override string type => "float";
        public double x;
        public double y;
        public double z;
        public string text;
        public FloatTone tone;
    }

    public sealed class SoundEffect : SimEffect
    {
        public override string type => "sound";
        public SoundId id;
        public double? x;
        public double? z;
    }

    public sealed class PulseEffect : SimEffect
    {
        public override string type => "pulse";
        public EntityRef entity;
    }

    public enum SoundId
    {
        engineIdle, reverseBeep, forklift, loadClunk, chime, click, success, warning, cash,
        /// <summary>A dock's roll-up door starting to open or close.</summary>
        dockDoor,
        /// <summary>A forklift's mast lifting.</summary>
        forkLift,
        /// <summary>A sorter's scanner reading a pallet's label, and the label printer.</summary>
        scan,
        /// <summary>A pallet landing on a rack's wire deck.</summary>
        rackClunk,
        /// <summary>A forklift's motor failing.</summary>
        breakdown,
    }
}
