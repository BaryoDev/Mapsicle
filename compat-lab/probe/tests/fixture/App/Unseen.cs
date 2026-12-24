using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using AutoMapper;

namespace App
{
    // Each of these once hid a fault: what went in, or what was there before, happened to give the same result.
    public class Draft { public string Text { get; set; } }
    public class Post { public string Text { get; set; } public bool Hidden { get; set; } }
    public class Note { public string Text { get; set; } public bool Shown { get; set; } = true; }
    public class Stamp { public string Text { get; set; } public DateTime Written { get; set; } = DateTime.UtcNow; }

    public class HallDto { public ShowDto Opening { get; set; } public List<ShowDto> Shows { get; set; } }
    public class ShowDto { public DateTime On { get; set; } }
    public class Hall { public Show Opening { get; set; } public List<Show> Shows { get; set; } }
    public class Show
    {
        public Show(DateTime on) => On = on > DateTime.Now ? on : throw new ArgumentException("too late");
        public DateTime On { get; }
    }

    public class Shelf
    {
        public Shelf(IReadOnlyList<Jar> jars) => Jars = jars;
        public IReadOnlyList<Jar> Jars { get; }
    }
    public class Jar { public Lid Lid { get; set; } }
    public struct Lid { public int Size { get; set; } }
    public class ShelfDto { public List<JarDto> Jars { get; set; } }
    public class JarDto { public Guid Lid { get; set; } }

    public class ParcelDto { public string From { get; set; } public string To { get; set; } }
    public class Parcel { public Code From { get; set; } public Code To { get; set; } }
    public struct Code
    {
        readonly string _text;
        public Code(string text) => _text = text.Length == 24 && text.All(Uri.IsHexDigit) ? text : throw new FormatException("not a code");
        public static explicit operator Code(string text) => new Code(text);
        public string Text => _text;
    }

    public class Cart { public List<CartLine> Lines { get; set; } }
    public class CartLine { public City From { get; set; } }
    public class CartDto { public List<CartLineDto> Lines { get; set; } }
    public class CartLineDto { public string FromName { get; set; } }

    public class Crate { public string Text { get; set; } }
    public class CrateDto { public string Label { get; set; } public string Text { get; set; } public string Stack { get; set; } }

    // A JSON token is made like this one: a list of its own kind.
    public class Token : List<Token> { }
    public class Paper { public string Title { get; set; } public Token Root { get; set; } }
    public class PaperDto { public string Title { get; set; } public Token Root { get; set; } }

    // Neither table has an order of its own. It is another one in every process.
    public class Tables
    {
        readonly ConcurrentDictionary<string, int> _words = new(Enumerable.Range(0, 20).ToDictionary(n => "word " + n));
        readonly ConcurrentDictionary<object, int> _objects = new(Enumerable.Range(0, 20).ToDictionary(n => (object)new City { Name = "city " + n }));
        // Made without its constructor, as an unusual map can leave one, it throws when it is asked for its text.
        readonly System.Net.IPEndPoint _halfMade = (System.Net.IPEndPoint)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(System.Net.IPEndPoint));
    }

    public static class Unseen
    {
        public static void Add(Profile profile)
        {
            profile.CreateMap<Draft, Post>().ForMember(d => d.Hidden, o => o.MapFrom(s => false));
            profile.CreateMap<Draft, Note>().ForMember(d => d.Shown, o => o.MapFrom(s => true));
            profile.CreateMap<Draft, Stamp>().ForMember(d => d.Written, o => o.MapFrom(s => DateTime.UtcNow));
            profile.CreateMap<HallDto, Hall>();
            profile.CreateMap<ShowDto, Show>();
            profile.CreateMap<Shelf, ShelfDto>();
            profile.CreateMap<Jar, JarDto>();
            profile.CreateMap<ParcelDto, Parcel>();
            profile.CreateMap<Cart, CartDto>();
            profile.CreateMap<Cart, Tables>().ConvertUsing(s => new Tables());
            profile.CreateMap<Paper, PaperDto>();
            profile.CreateMap<CartLine, CartLineDto>().ForMember(d => d.FromName, o => o.MapFrom(s => s.From != null ? s.From.Name : "nowhere"));
            profile.CreateMap<Crate, CrateDto>().ForMember(d => d.Label, o => o.MapFrom((source, destination, member, context) => context.Items["label"]))
                .ForMember(d => d.Stack, o => o.MapFrom((source, destination, member, context) => context.Items["stack"]));
        }
    }
}
