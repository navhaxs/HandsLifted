using System;
using System.Xml;
using System.Xml.Schema;
using System.Xml.Serialization;
using Newtonsoft.Json;

namespace HandsLiftedApp.Data.Data.Models.Types
{
    [JsonConverter(typeof(XmlFontWeightJsonConverter))]
    public class XmlFontWeight : IXmlSerializable
    {
        private SlideFontWeight m_value = SlideFontWeight.Normal;

        public override bool Equals(object? obj)
        {
            if (obj is XmlFontWeight fw)
            {
                return ((SlideFontWeight)fw).Equals(m_value);
            }

            return base.Equals(obj);
        }

        public override int GetHashCode() => m_value.GetHashCode();

        public XmlFontWeight()
        {
        }

        public XmlFontWeight(SlideFontWeight source)
        {
            m_value = source;
        }

        public static explicit operator XmlFontWeight(SlideFontWeight o)
        {
            return new XmlFontWeight(o);
        }

        public static implicit operator SlideFontWeight(XmlFontWeight xmlFontWeight)
        {
            return xmlFontWeight.m_value;
        }

        public static implicit operator int(XmlFontWeight xmlFontWeight)
        {
            return (int)xmlFontWeight.m_value;
        }

        public static implicit operator XmlFontWeight(int fontWeightAsNumber)
        {
            return new XmlFontWeight((SlideFontWeight)fontWeightAsNumber);
        }

        public static implicit operator XmlFontWeight(Int64 fontWeightAsNumber)
        {
            return new XmlFontWeight((SlideFontWeight)fontWeightAsNumber);
        }

        public static implicit operator XmlFontWeight(string fontWeightAsNumber)
        {
            Enum.TryParse(fontWeightAsNumber, out SlideFontWeight asFontWeight);
            return new XmlFontWeight(asFontWeight);
        }

        public static implicit operator string(XmlFontWeight o)
        {
            return o == null ? default(SlideFontWeight).ToString() : o.m_value.ToString();
        }

        public override string ToString()
        {
            return m_value.ToString();
        }

        public void WriteXml(XmlWriter writer)
        {
            writer.WriteString(m_value.ToString());
        }

        public void ReadXml(XmlReader reader)
        {
            string asString = reader.ReadElementContentAsString();

            try
            {
                if (int.TryParse(asString, out var fontWeightAsNumber))
                {
                    this.m_value = (SlideFontWeight)fontWeightAsNumber;
                }
                else
                {
                    Enum.TryParse(asString, out SlideFontWeight asFontWeight);
                    this.m_value = asFontWeight;
                }
            }
            catch (Exception)
            {
                this.m_value = SlideFontWeight.Normal;
            }
        }

        public XmlSchema GetSchema()
        {
            return null;
        }
    }
}
