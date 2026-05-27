using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace GeneratedModels
{

    [XmlRoot("Catalog")]
    public class Catalog
    {
        [XmlAttribute("created")]
        public DateTime Created { get; set; }

        [XmlAttribute("id")]
        public int Id { get; set; }

        [XmlElement("Book")]
        public List<Catalog_Book> Books { get; set; } = new();

    }

    public class Catalog_Book
    {
        [XmlAttribute("isbn")]
        public string Isbn { get; set; } = string.Empty;

        [XmlElement("Author")]
        public string Author { get; set; } = string.Empty;

        [XmlElement("Price")]
        public decimal Price { get; set; }

        [XmlElement("Published")]
        public bool Published { get; set; }

        [XmlElement("Stock")]
        public int Stock { get; set; }

        [XmlElement("Title")]
        public string Title { get; set; } = string.Empty;

    }
}
