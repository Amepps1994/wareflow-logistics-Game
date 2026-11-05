using System;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    /// <summary>
    /// A string-keyed map that iterates in insertion order, as a JavaScript object does. The simulation's dispatch
    /// order (which truck moves first, which forklift gets the job) follows `Object.values(s.trucks)`, so every
    /// `Record&lt;string, X&gt;` of the original is one of these rather than a <see cref="Dictionary{TKey,TValue}"/>,
    /// whose order is unspecified once keys have been removed. The indexer returns null (default) for a missing key,
    /// as `s.trucks[id]` is `undefined` in the original, so translated code keeps its `?.` and `?? ` shape.
    /// Serialised as a JSON object in insertion order (see <see cref="OrderedMapConverter"/>).
    /// </summary>
    [JsonConverter(typeof(OrderedMapConverter))]
    public sealed class OrderedMap<T> : IEnumerable<KeyValuePair<string, T>>
    {
        readonly Dictionary<string, T> map;
        readonly List<string> keys;

        public OrderedMap()
        {
            map = new Dictionary<string, T>();
            keys = new List<string>();
        }

        public OrderedMap(int capacity)
        {
            map = new Dictionary<string, T>(capacity);
            keys = new List<string>(capacity);
        }

        public int Count => keys.Count;

        public T this[string key]
        {
            get => key != null && map.TryGetValue(key, out var v) ? v : default;
            set
            {
                if (!map.ContainsKey(key)) keys.Add(key);
                map[key] = value;
            }
        }

        public bool ContainsKey(string key) => key != null && map.ContainsKey(key);

        public bool TryGetValue(string key, out T value)
        {
            if (key != null) return map.TryGetValue(key, out value);
            value = default;
            return false;
        }

        public bool Remove(string key)
        {
            if (key == null || !map.Remove(key)) return false;
            keys.Remove(key);
            return true;
        }

        public void Clear()
        {
            map.Clear();
            keys.Clear();
        }

        /// <summary>The keys in insertion order (`Object.keys`). A snapshot: safe to remove entries while walking it.</summary>
        public List<string> Keys => new List<string>(keys);

        /// <summary>The values in insertion order (`Object.values`). A snapshot: safe to remove entries while walking it.</summary>
        public List<T> Values
        {
            get
            {
                var o = new List<T>(keys.Count);
                for (int i = 0; i < keys.Count; i++) o.Add(map[keys[i]]);
                return o;
            }
        }

        /// <summary>Walk the values in order without copying (do not add or remove entries meanwhile).</summary>
        public ValueEnumerable ValuesInPlace => new ValueEnumerable(this);

        public struct ValueEnumerable : IEnumerable<T>
        {
            readonly OrderedMap<T> m;
            public ValueEnumerable(OrderedMap<T> m) => this.m = m;
            public ValueEnumerator GetEnumerator() => new ValueEnumerator(m);
            IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        public struct ValueEnumerator : IEnumerator<T>
        {
            readonly OrderedMap<T> m;
            int i;
            public ValueEnumerator(OrderedMap<T> m)
            {
                this.m = m;
                i = -1;
            }
            public T Current => m.map[m.keys[i]];
            object IEnumerator.Current => Current;
            public bool MoveNext() => ++i < m.keys.Count;
            public void Reset() => i = -1;
            public void Dispose() { }
        }

        public IEnumerator<KeyValuePair<string, T>> GetEnumerator()
        {
            for (int i = 0; i < keys.Count; i++) yield return new KeyValuePair<string, T>(keys[i], map[keys[i]]);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>The first value whose predicate holds, in insertion order (`Object.values(x).find(...)`).</summary>
        public T Find(Func<T, bool> pred)
        {
            for (int i = 0; i < keys.Count; i++)
            {
                var v = map[keys[i]];
                if (pred(v)) return v;
            }
            return default;
        }

        public bool Some(Func<T, bool> pred)
        {
            for (int i = 0; i < keys.Count; i++)
                if (pred(map[keys[i]])) return true;
            return false;
        }

        public int CountWhere(Func<T, bool> pred)
        {
            int n = 0;
            for (int i = 0; i < keys.Count; i++)
                if (pred(map[keys[i]])) n++;
            return n;
        }
    }

    /// <summary>Reads and writes an <see cref="OrderedMap{T}"/> as a JSON object, keeping the key order.</summary>
    public sealed class OrderedMapConverter : JsonConverter
    {
        public override bool CanConvert(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(OrderedMap<>);

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            var t = value.GetType();
            var valueType = t.GetGenericArguments()[0];
            writer.WriteStartObject();
            foreach (var entry in (IEnumerable)value)
            {
                var kv = entry.GetType();
                var key = (string)kv.GetProperty("Key").GetValue(entry);
                var val = kv.GetProperty("Value").GetValue(entry);
                writer.WritePropertyName(key);
                serializer.Serialize(writer, val, valueType);
            }
            writer.WriteEndObject();
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return null;
            var valueType = objectType.GetGenericArguments()[0];
            var map = existingValue ?? Activator.CreateInstance(objectType);
            var setter = objectType.GetProperty("Item");
            if (reader.TokenType != JsonToken.StartObject) throw new JsonSerializationException($"Expected an object for {objectType.Name}, got {reader.TokenType}.");
            while (reader.Read())
            {
                if (reader.TokenType == JsonToken.EndObject) break;
                if (reader.TokenType != JsonToken.PropertyName) throw new JsonSerializationException($"Expected a property name in {objectType.Name}, got {reader.TokenType}.");
                var key = (string)reader.Value;
                if (!reader.Read()) throw new JsonSerializationException("Unexpected end of JSON.");
                var val = serializer.Deserialize(reader, valueType);
                setter.SetValue(map, val, new object[] { key });
            }
            return map;
        }
    }
}
