namespace Cxm.Desktop.Services;

/// <summary>Current size of the terminal on screen, so a new Codex starts at the right size.</summary>
public sealed class TerminalSize
{
    public int Columns { get; set; } = 120;
    public int Rows { get; set; } = 30;
}
