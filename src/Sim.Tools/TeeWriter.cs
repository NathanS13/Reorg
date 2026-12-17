using System.IO;
using System.Text;

namespace Reorg.Tools;

/// <summary>Writes everything to two places. The tools use it to keep a copy of their output in sessions/last-run.txt, so a long report can be read whole.</summary>
internal sealed class TeeWriter : TextWriter
{
    private readonly TextWriter _first, _second;

    public TeeWriter(TextWriter first, TextWriter second) { _first = first; _second = second; }

    public override Encoding Encoding => _first.Encoding;
    public override void Write(char value) { _first.Write(value); _second.Write(value); }
    public override void Write(string? value) { _first.Write(value); _second.Write(value); }
    public override void WriteLine(string? value) { _first.WriteLine(value); _second.WriteLine(value); }
    public override void Flush() { _first.Flush(); _second.Flush(); }
}
