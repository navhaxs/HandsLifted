using System;
using System.Xml;
using System.Xml.Schema;
using System.Xml.Serialization;
using Newtonsoft.Json;

namespace HandsLiftedApp.Data.Data.Models.Types
{
    /// <summary>
    /// A font family as text, UI-free. Keeps the string form Avalonia's <c>FontFamily.ToString()</c> produced: a single name
    /// stays as is, a comma list becomes <c>compositefont:A, B#A, B</c>. Core turns it into an Avalonia FontFamily with
    /// <c>FontFamily.Parse</c>.
    /// </summary>
    [JsonConverter(typeof(XmlFontFamilyJsonConverter))]
    public class XmlFontFamily : IXmlSerializable
    {
        public const string DefaultFontFamilyName = "$Default";
        private const string CompositePrefix = "compositefont:";

        private string m_value = "Arial";

        public XmlFontFamily() { }

        public XmlFontFamily(string source) { m_value = Normalize(source); }

        /// <summary>Same text Avalonia's FontFamily.Parse(text).ToString() gave; throws for empty text like Parse did.</summary>
        private static string Normalize(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("Font family is empty", nameof(text));

            // already in composite form (what we write): keep, or every load would wrap it again
            if (text.StartsWith(CompositePrefix, StringComparison.OrdinalIgnoreCase) || text.Contains("://"))
                return text;

            return text.Contains(',') ? $"{CompositePrefix}{text}#{text}" : text;
        }

        public static implicit operator XmlFontFamily(string fontFamilyAsString)
        {
            try
            {
                return new XmlFontFamily(fontFamilyAsString);
            }
            catch (Exception)
            {
                return new XmlFontFamily(DefaultFontFamilyName);
            }
        }

        // to string
        public static implicit operator string(XmlFontFamily o)
        {
            return o == null ? string.Empty : o.m_value;
        }

        public override string ToString() => m_value;

        public void WriteXml(XmlWriter writer)
        {
            writer.WriteString(m_value);
        }

        public void ReadXml(XmlReader reader)
        {
            string fontFamilyAsString = reader.ReadElementContentAsString();

            try
            {
                this.m_value = Normalize(fontFamilyAsString);
            }
            catch (Exception)
            {
                this.m_value = DefaultFontFamilyName;
            }
        }

        public XmlSchema GetSchema()
        {
            return null;
        }
    }
}
