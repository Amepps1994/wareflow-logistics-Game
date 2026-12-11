using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;

namespace WareFlow.Sim
{
    /// <summary>
    /// One JSON configuration for the whole simulation, shaped to read and write the TypeScript game's saves byte for
    /// byte in meaning: camelCase member names as declared, enums as their member names (which are the original's
    /// string literals), tagged unions by their `kind`/`op`/`type` property, insertion-ordered maps, and optional
    /// members left out when null.
    /// </summary>
    public static class Json
    {
        public static readonly JsonSerializerSettings Settings = Make();

        static JsonSerializerSettings Make()
        {
            var s = new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Include,
                DefaultValueHandling = DefaultValueHandling.Include,
                Formatting = Formatting.None,
                FloatParseHandling = FloatParseHandling.Double,
                DateParseHandling = DateParseHandling.None,
                MissingMemberHandling = MissingMemberHandling.Ignore,
                ObjectCreationHandling = ObjectCreationHandling.Replace,
            };
            s.Converters.Add(new StrictEnumConverter());
            s.Converters.Add(new OrderedMapConverter());
            foreach (var c in Tagged.Converters) s.Converters.Add(c);
            return s;
        }

        public static string Stringify(object value) => JsonConvert.SerializeObject(value, Settings);

        public static T Parse<T>(string json) => JsonConvert.DeserializeObject<T>(json, Settings);

        public static JObject ParseObject(string json) => JObject.Parse(json);
    }

    /// <summary>
    /// A value a save holds that this game does not know: an enum member or a tagged union's kind that a newer WareFlow added
    /// (they come without a new SAVE.version). SaveSystem tells such a save apart from a damaged one by it (audit 2.10).
    /// </summary>
    public sealed class UnknownValueException : JsonSerializationException
    {
        public UnknownValueException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>Enums as their member names (StringEnumConverter), an unknown name read as an UnknownValueException.</summary>
    public sealed class StrictEnumConverter : StringEnumConverter
    {
        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            try
            {
                return base.ReadJson(reader, objectType, existingValue, serializer);
            }
            catch (JsonSerializationException e) when (reader.TokenType == JsonToken.String)
            {
                var t = Nullable.GetUnderlyingType(objectType) ?? objectType;
                throw new UnknownValueException($"Unknown value '{reader.Value}' for {t.Name} at {reader.Path}.", e);
            }
        }
    }

    /// <summary>
    /// Reads a tagged union (a class hierarchy whose subclasses each answer to one value of a tag property) into the
    /// right subclass. Registered for the base type only, so writing uses the subclass's ordinary members, where the
    /// tag is a get-only property.
    /// </summary>
    public sealed class TaggedConverter<TBase> : JsonConverter where TBase : class
    {
        readonly string tag;
        readonly Dictionary<string, Type> types;

        public TaggedConverter(string tag, Dictionary<string, Type> types)
        {
            this.tag = tag;
            this.types = types;
        }

        public override bool CanConvert(Type t) => t == typeof(TBase);
        public override bool CanWrite => false;

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) => throw new NotSupportedException();

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return null;
            var jo = JObject.Load(reader);
            var k = (string)jo[tag];
            if (k == null || !types.TryGetValue(k, out var type))
                throw new UnknownValueException($"Unknown {tag} '{k}' for {typeof(TBase).Name} at {reader.Path}.");
            var obj = Activator.CreateInstance(type);
            using (var sub = jo.CreateReader()) serializer.Populate(sub, obj);
            return obj;
        }
    }

    /// <summary>The tagged unions of the data model and the tag each one is keyed on.</summary>
    public static class Tagged
    {
        public static readonly List<JsonConverter> Converters = new List<JsonConverter>
        {
            new TaggedConverter<PalletLocation>("kind", new Dictionary<string, Type>
            {
                ["truck"] = typeof(PalletOnTruck),
                ["slot"] = typeof(PalletInSlot),
                ["forklift"] = typeof(PalletOnForklift),
                ["staff"] = typeof(PalletWithStaff),
                ["conveyor"] = typeof(PalletOnConveyor),
            }),
            new TaggedConverter<TruckGoal>("kind", new Dictionary<string, Type>
            {
                ["none"] = typeof(TruckGoalNone),
                ["gate"] = typeof(TruckGoalGate),
                ["dock"] = typeof(TruckGoalDock),
                ["stall"] = typeof(TruckGoalStall),
                ["exit"] = typeof(TruckGoalExit),
            }),
            new TaggedConverter<ForkliftStep>("op", new Dictionary<string, Type>
            {
                ["drive"] = typeof(StepDrive),
                ["turn"] = typeof(StepTurn),
                ["advance"] = typeof(StepAdvance),
                ["fork"] = typeof(StepFork),
                ["acquire"] = typeof(StepAcquire),
                ["release"] = typeof(StepRelease),
                ["pick"] = typeof(StepPick),
                ["drop"] = typeof(StepDrop),
                ["charge"] = typeof(StepCharge),
                ["scan"] = typeof(StepScan),
                ["hold"] = typeof(StepHold),
                ["replan"] = typeof(StepReplan),
                ["finish"] = typeof(StepFinish),
                ["paperwork"] = typeof(StepPaperwork),
            }),
            new TaggedConverter<TaskEndpoint>("kind", new Dictionary<string, Type>
            {
                ["truck"] = typeof(EndpointTruck),
                ["slot"] = typeof(EndpointSlot),
                ["storage"] = typeof(EndpointStorage),
                ["outbound"] = typeof(EndpointOutbound),
            }),
            new TaggedConverter<StaffPost>("kind", new Dictionary<string, Type>
            {
                ["forklift"] = typeof(PostForklift),
                ["dock"] = typeof(PostDock),
                ["gate"] = typeof(PostGate),
                ["break"] = typeof(PostBreak),
                ["office"] = typeof(PostOffice),
                ["sort"] = typeof(PostSort),
                ["repack"] = typeof(PostRepack),
            }),
            new TaggedConverter<TractorPlanStep>("kind", new Dictionary<string, Type>
            {
                ["backOut"] = typeof(TractorBackOut),
                ["driveTo"] = typeof(TractorDriveTo),
                ["backOff"] = typeof(TractorBackOff),
                ["escape"] = typeof(TractorEscape),
            }),
        };
    }

    /// <summary>`Partial&lt;Record&lt;K, number&gt;&gt;` helpers: a missing key reads as 0, as `x[k] ?? 0` does in the original.</summary>
    public static class RecordExtensions
    {
        public static double Get<K>(this Dictionary<K, double> d, K key) => d != null && d.TryGetValue(key, out var v) ? v : 0;

        public static int Get<K>(this Dictionary<K, int> d, K key) => d != null && d.TryGetValue(key, out var v) ? v : 0;

        public static void Add<K>(this Dictionary<K, double> d, K key, double delta) => d[key] = d.Get(key) + delta;

        public static void Add<K>(this Dictionary<K, int> d, K key, int delta) => d[key] = d.Get(key) + delta;
    }
}
