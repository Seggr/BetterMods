using System;
using System.Collections.Generic;
using System.Text.Json;

namespace BetterMods.Localization
{
    /// <summary>
    /// One parsed <c>lang\&lt;code&gt;.json</c>: English key to text, or to a plural object
    /// (<c>{ "one": "...", "other": "..." }</c>). Pure; also compiled into the localization tool.
    /// An empty text counts as "not translated".
    /// </summary>
    public sealed class TrCatalog
    {
        public static readonly TrCatalog Empty = new TrCatalog();

        public readonly Dictionary<string, string> Texts = new Dictionary<string, string>(StringComparer.Ordinal);

        public readonly Dictionary<string, Dictionary<string, string>> Plurals = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        /// <summary>Keys the file holds more than once; the last one wins.</summary>
        public readonly List<string> Duplicates = new List<string>();

        /// <summary>Throws when the text is not a JSON object of texts and plural objects.</summary>
        public static TrCatalog Parse(string json)
        {
            TrCatalog catalog = new TrCatalog();
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new FormatException("the file is not a JSON object");

            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (!seen.Add(property.Name))
                {
                    catalog.Duplicates.Add(property.Name);
                    catalog.Texts.Remove(property.Name);
                    catalog.Plurals.Remove(property.Name);
                }

                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    string text = property.Value.GetString();
                    if (text.Length > 0) catalog.Texts[property.Name] = text;
                }
                else if (property.Value.ValueKind == JsonValueKind.Object)
                {
                    Dictionary<string, string> forms = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (JsonProperty form in property.Value.EnumerateObject())
                    {
                        if (form.Value.ValueKind != JsonValueKind.String) throw new FormatException("a plural form of \"" + property.Name + "\" is not a text");
                        string text = form.Value.GetString();
                        if (text.Length > 0) forms[form.Name] = text;
                    }

                    if (forms.Count > 0) catalog.Plurals[property.Name] = forms;
                }
                else
                {
                    throw new FormatException("\"" + property.Name + "\" is neither a text nor a plural object");
                }
            }

            return catalog;
        }
    }
}
