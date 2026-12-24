using AutoMapper;
using AutoMapper.QueryableExtensions;

var config = new MapperConfiguration(cfg =>
    cfg.CreateMap<Book, BookDto>()
        .ForMember(d => d.Reviews, o => o.MapFrom(s => s.Reviews.Count)));

IQueryable<Book> books = new[]
{
    new Book { Title = "Dune", Author = new Author { Name = "Herbert" }, Reviews = { "Long", "Great" } },
    new Book { Title = "Emma", Author = new Author { Name = "Austen" }, Reviews = { "Sharp" } },
}.AsQueryable();

var query = books.ProjectTo<BookDto>(config).Where(b => b.Reviews > 1);

// The mapping is part of the query, which is what lets a database run it.
Console.WriteLine(query.Expression);
foreach (var book in query)
    Console.WriteLine($"{book.Title} by {book.AuthorName}, {book.Reviews} reviews");

class Author { public string Name { get; set; } }

class Book
{
    public string Title { get; set; }
    public Author Author { get; set; }
    public List<string> Reviews { get; } = new();
}

class BookDto
{
    public string Title { get; set; }
    public string AuthorName { get; set; }
    public int Reviews { get; set; }
}
