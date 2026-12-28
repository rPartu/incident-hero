using System.Globalization;
using System.Text;

namespace IncidentHero.Agent.Tools.Formatting;

// Builds the text of one tool result and keeps it under the size cap: the heading and other lines
// always go in, then rows in order until the next one wouldn't fit. About 6,000 characters is 1,500
// tokens.
public sealed class OutputBuilder(string heading, int cap = OutputBuilder.DefaultCap)
{
    public const int DefaultCap = 6000;

    // Room kept for the closing notes.
    private const int Reserve = 100;

    private readonly StringBuilder _body = new();
    private readonly List<string> _notes = [];
    private int _cutRows;

    // True until a formatter writes something, which it doesn't when a query matched nothing.
    public bool IsEmpty => _body.Length == 0;

    public void Line(string line) => _body.Append(line).Append('\n');

    // A row is a line, or a short block of lines that belongs together. Once one row doesn't fit,
    // every later row is cut too, so what is shown is always the start of the ordered list.
    public void Row(string row)
    {
        var length = heading.Length + 1 + _body.Length + row.Length + 1;
        if (_cutRows == 0 && length <= cap - Reserve)
        {
            Line(row);
        }
        else
        {
            _cutRows++;
        }
    }

    // A closing line, such as how many series were left out.
    public void Note(string note) => _notes.Add(note);

    public override string ToString()
    {
        var text = new StringBuilder(heading).Append('\n').Append(_body);
        foreach (var note in _notes)
        {
            text.Append(note).Append('\n');
        }
        if (_cutRows > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"... {_cutRows} more rows cut to stay under the {cap:N0}-character limit; narrow the query to see them.\n");
        }
        return text.ToString().TrimEnd('\n');
    }
}
