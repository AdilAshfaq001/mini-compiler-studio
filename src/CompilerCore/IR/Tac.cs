namespace CompilerCore.IR;

/// <summary>A three-address instruction: Result = Arg1 Op Arg2, or Result = Arg1 when Op is "=".</summary>
public sealed class TacInstr
{
    public string Op { get; set; }
    public string Arg1 { get; set; }
    public string Arg2 { get; set; }
    public string Result { get; set; }
    /// <summary>Optimisation note shown next to the instruction.</summary>
    public string Note { get; set; } = "";

    public TacInstr(string op, string arg1, string arg2, string result)
    {
        Op = op; Arg1 = arg1; Arg2 = arg2; Result = result;
    }

    public static TacInstr Copy(string result, string src) => new("=", src, "", result);

    public bool IsCopy => Op == "=";
    public bool IsBinary => Op is "+" or "-" or "*" or "/";

    public TacInstr Clone() => new(Op, Arg1, Arg2, Result) { Note = Note };

    public override string ToString() => IsCopy ? $"{Result} = {Arg1}" : $"{Result} = {Arg1} {Op} {Arg2}";

    public static bool IsTemp(string name) => name.Length > 1 && name[0] == 't' && name.Skip(1).All(char.IsDigit);

    public static bool IsConst(string s) => s.Length > 0 && (char.IsDigit(s[0]) || s[0] == '.' || s[0] == '\'' || (s[0] == '-' && s.Length > 1));

    public static bool TryValue(string s, out double v)
    {
        v = 0;
        if (s.StartsWith('\'') && s.Length == 3) { v = s[1]; return true; }
        return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v);
    }

    public static string Format(double v, bool isFloat)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (v == 0) v = 0; // no "-0.0"
        if (isFloat || v != Math.Floor(v))
        {
            if (v == Math.Floor(v) && Math.Abs(v) < 1e15) return v.ToString("0.0", inv);
            // keep enough digits that folding a chain of float constants does not drift (0.2666666667, not 0.266667)
            string s = v.ToString("0.##########", inv);
            return s is "0" or "-0" ? v.ToString("G10", inv) : s;
        }
        return Math.Abs(v) < 9e18 ? ((long)v).ToString(inv) : v.ToString("0", inv);
    }
}
