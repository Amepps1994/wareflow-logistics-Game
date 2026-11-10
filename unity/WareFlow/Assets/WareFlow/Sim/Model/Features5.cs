using System.Collections.Generic;
using Newtonsoft.Json;
using WareFlow.Sim.Config;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // Round 5, new features: the accreditations each site can earn in an audit (Config/Accreditation). The record lives
    // in Progress (one for the company, shared by every site), keyed by site, and is missing until the first audit is
    // booked, so a career that never books one saves exactly as before, and a save from before loads and plays unchanged.
    // -----------------------------------------------------------------------------------------------------------------

    public sealed partial class Progress
    {
        /// <summary>Accreditations and audits (Config/Accreditation): missing until the first audit is booked.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public AccreditationBook accreditation;
    }

    public sealed partial class ContractOffer
    {
        /// <summary>
        /// The accreditation that priced this offer (Config/Accreditation id): its trade's premium at a certified site, or
        /// its specialist client's rate. Missing on every other offer.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string scheme;
        /// <summary>The factor it put on the rates (1.06 for a 6% premium); missing with `scheme`.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? schemePay;
    }

    /// <summary>Every site's certificates, the audits booked or under way, and the audits finished lately.</summary>
    public sealed class AccreditationBook
    {
        /// <summary>Audits booked so far (their ids are AU-1, AU-2 …).</summary>
        public int seq;
        /// <summary>One certificate per site and scheme: the latest, kept once it lapses (then `lapsed`).</summary>
        public List<Certificate> certs = new List<Certificate>();
        /// <summary>Audits booked or under way.</summary>
        public List<Audit> audits = new List<Audit>();
        /// <summary>Audits finished, oldest first (the last Accreditation.KEEP_HISTORY).</summary>
        public List<AuditRecord> history = new List<AuditRecord>();
    }

    /// <summary>A site's certificate for one scheme.</summary>
    public sealed class Certificate
    {
        public string site;
        public string scheme;
        /// <summary>"AA" to "D", from the audit that granted it.</summary>
        public string grade;
        /// <summary>Granted from an unannounced audit (shown as "AA+").</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? unannounced;
        /// <summary>Sim time it was granted, and the sim time it runs to.</summary>
        public double since;
        public double until;
        /// <summary>The game day it was granted.</summary>
        public int day;
        /// <summary>The renewal reminder has been given for this term.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? warned;
        /// <summary>It has run out (or been withdrawn after a failed audit): kept for the record.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? lapsed;
    }

    /// <summary>What the auditor read off the site at the start of the audit and at their last look.</summary>
    public sealed class AuditCounters
    {
        public int completed;
        public int late;
        public int perfect;
        public int accidents;
        public int nearMisses;
        public int cold;
        public double shrink;
    }

    /// <summary>One thing the auditor wrote down.</summary>
    public sealed class AuditFinding
    {
        public double at;
        /// <summary>The check it falls under (Config/AuditCheck), and what it says.</summary>
        public AuditCheck check;
        public string text;
        public bool major;
    }

    /// <summary>An audit booked or under way at a site.</summary>
    public sealed class Audit
    {
        /// <summary>AU-1 …</summary>
        public string id;
        public string site;
        public string scheme;
        /// <summary>The auditor comes unannounced on a day of their own choosing.</summary>
        public bool unannounced;
        /// <summary>Sim time the auditor arrives and leaves.</summary>
        public double at;
        public double until;
        /// <summary>The fee paid when it was booked, and the game day it was booked on.</summary>
        public double fee;
        public int bookedDay;
        /// <summary>The auditor is on site (from `at`), and the counters read then and at the last look.</summary>
        public bool started;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public AuditCounters start;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public AuditCounters last;
        public List<AuditFinding> findings = new List<AuditFinding>();
    }

    /// <summary>A finished audit: where, which scheme, how it went.</summary>
    public sealed class AuditRecord
    {
        public string site;
        public string scheme;
        /// <summary>"AA" to "D", or null when it failed.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string grade;
        public bool unannounced;
        public int day;
        public int majors;
        public int minors;
        /// <summary>The shipments it judged and how many of them were on time.</summary>
        public int sampled;
        public int onTime;
        /// <summary>The findings' words, in the order they were made.</summary>
        public List<string> findings = new List<string>();
    }
}
