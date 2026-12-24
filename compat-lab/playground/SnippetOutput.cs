using System.Text;

namespace Mapsicle.Playground;

/// <summary>
/// Keeps what a snippet prints, and sends each piece to the page at once. A snippet in an endless
/// loop is killed from outside, and what was still waiting here to be sent would be lost.
/// </summary>
internal sealed class SnippetOutput : TextWriter
{
    private const int Limit = 200_000;

    private readonly StringBuilder _text = new();
    private bool _full;

    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value) => Write([value]);

    public override void Write(string? value) => Add(value ?? "");

    public override void Write(char[] buffer, int index, int count) => Add(new string(buffer, index, count));

    public override void Write(ReadOnlySpan<char> value) => Add(value.ToString());

    public override void WriteLine(string? value) => Add(value + NewLine);

    public override string ToString() => _text.ToString();

    private void Add(string value)
    {
        if (_full || value.Length == 0)
            return;
        if (_text.Length + value.Length > Limit)
        {
            value = $"{value.AsSpan(0, Limit - _text.Length)}\n[more than {Limit} characters printed, the rest is left out]\n";
            _full = true;
        }
        _text.Append(value);
        Page.Output(value);
    }
}
