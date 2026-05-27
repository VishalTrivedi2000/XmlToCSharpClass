using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace GeneratedModels
{

    [XmlRoot("Root", Namespace = "http://example.com/default")]
    public class Root
    {
        [XmlElement("LegacyId", Namespace = "http://example.com/default")]
        public int LegacyId { get; set; }

        [XmlElement("Person", Namespace = "http://example.com/schema")]
        public List<Root_Person_Schema> Persons { get; set; } = new();

    }

    public class Root_Person_Schema
    {
        [XmlAttribute("Id", Namespace = "http://example.com/schema")]
        public int Id { get; set; }

        [XmlElement("Age", Namespace = "http://example.com/schema")]
        public int Age { get; set; }

        [XmlElement("Name", Namespace = "http://example.com/schema")]
        public string Name { get; set; } = string.Empty;

    }
}
