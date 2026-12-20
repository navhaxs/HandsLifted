using System;
using System.Xml;
using System.Xml.Schema;
using System.Xml.Serialization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HandsLiftedApp.Data.Data.Models.Types
{
    // Newtonsoft can't see m_value (private, no public props), so without this converter
    // JsonConvert.SerializeObject writes "{}" for any XmlColor field and the color is lost
    // on the next JsonConvert.DeserializeObject (used for appstate.json / AppPreferencesViewModel).
    [JsonConverter(typeof(XmlColorJsonConverter))]
    public class XmlColor : IXmlSerializable
    {
        private ArgbColor m_value = ArgbColor.Black;

        public XmlColor() { }
        public XmlColor(ArgbColor source) { m_value = source; }

        public static implicit operator ArgbColor?(XmlColor o)
        {
            return o == null ? default(ArgbColor?) : o.m_value;
        }

        public static implicit operator XmlColor?(string colorAsString)
        {
            try
            {
                return new XmlColor(ArgbColor.Parse(colorAsString)); // convert "colorAsString" to a colour
            }
            catch (Exception)
            {
                return new XmlColor(ArgbColor.Transparent); // set default colour if parsing fails (e.g. if colorAsString is empty)
            }
        }

        public static implicit operator XmlColor(ArgbColor? o)
        {
            return o == null ? null : new XmlColor(o.Value);
        }

        public static implicit operator ArgbColor(XmlColor o)
        {
            return o == null ? default(ArgbColor) : o.m_value;
        }

        public static implicit operator XmlColor(ArgbColor o)
        {
            return o == default(ArgbColor) ? null : new XmlColor(o);
        }

        public override string ToString() => m_value.ToString();

        public void WriteXml(XmlWriter writer)
        {
            writer.WriteString(m_value.ToString());
        }

        public void ReadXml(XmlReader reader)
        {
            string colorAsString = reader.ReadElementContentAsString();

            try
            {
                this.m_value = ArgbColor.Parse(colorAsString);
            }
            catch (Exception)
            {
                this.m_value = ArgbColor.Transparent; // set default colour if parsing fails (e.g. if colorAsString is empty)
            }
        }

        public XmlSchema GetSchema()
        {
            return null;
        }
    }

    public class XmlColorJsonConverter : JsonConverter<XmlColor>
    {
        public override void WriteJson(JsonWriter writer, XmlColor value, JsonSerializer serializer)
        {
            writer.WriteValue(((ArgbColor)value).ToString());
        }

        public override XmlColor ReadJson(JsonReader reader, Type objectType, XmlColor existingValue,
            bool hasExistingValue, JsonSerializer serializer)
        {
            // JToken.Load fully consumes whatever shape is at the reader's current position (string,
            // object, null...) so the reader stays in sync afterwards. Needed because old appstate.json
            // files written before this converter existed have "{}" here instead of a color string.
            var token = JToken.Load(reader);
            var colorAsString = token.Type == JTokenType.String ? token.Value<string>() : null;

            if (string.IsNullOrEmpty(colorAsString))
                return new XmlColor(ArgbColor.Transparent);

            try
            {
                return new XmlColor(ArgbColor.Parse(colorAsString));
            }
            catch (Exception)
            {
                return new XmlColor(ArgbColor.Transparent);
            }
        }
    }
}
