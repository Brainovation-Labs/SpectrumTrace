using System.Text;
using SpectrumTrace.Text;

namespace SpectrumTrace.Importers.Tests;

public sealed class CsvLinesTests {
    [Theory]
    [InlineData("\n", 3)]
    [InlineData("\r", 3)]
    [InlineData("\r\n", 3)]
    [InlineData("\n\r\n", 4)]
    public void A_quoted_line_break_is_kept_and_later_line_numbers_hold(string lineBreak, long next) {
        List<CsvRow> rows = Read($"a,\"one{lineBreak}two\",c\nd,e,f\n");

        Assert.Equal([$"a,\"one{lineBreak}two\",c", "d,e,f"], rows.Select(r => r.Text));
        Assert.Equal(["a", $"one{lineBreak}two", "c"], rows[0].Fields);
        Assert.Equal([1, next], rows.Select(r => r.Line));
    }

    [Fact]
    public void A_stray_quote_never_swallows_the_rows_after_it() {
        List<CsvRow> rows = Read("a,\"stray,c\nd,e,f\ng,\"h\",i\nj,\"stray,l\nm,n,o\n");

        Assert.Equal([1, 2, 3, 4, 5], rows.Select(r => r.Line));
        Assert.Equal([2, 3, 3, 2, 3], rows.Select(r => r.Fields.Count));
    }

    [Fact]
    public void Lines_that_do_not_make_a_complete_row_stay_as_they_are() {
        Assert.Equal(["a,\"x", "y\",c,d,e", "f,g,h"], Read("a,\"x\ny\",c,d,e\nf,g,h\n").Select(r => r.Text));
        Assert.Equal(["a,\"x", "y"], Read("a,\"x\ny").Select(r => r.Text));
        Assert.Equal(41, Read("a,\"x\n" + string.Concat(Enumerable.Repeat("y\n", 40))).Count);
    }

    [Fact]
    public void A_line_break_on_both_sides_of_the_buffer_is_still_one() {
        string filler = new('x', (1 << 16) - 4);

        Assert.Equal(["a,b" + filler, "d,e,f"], Read($"a,b{filler}\r\nd,e,f\r\n").Select(r => r.Text));
        Assert.Equal(["a," + filler, "d,e,f"], Read($"a,{filler}\r\nd,e,f\r\n").Select(r => r.Text));
        Assert.Equal(["ab," + filler, "d,e,f"], Read($"ab,{filler}\r\nd,e,f\r\n").Select(r => r.Text));
    }

    [Fact]
    public void Nul_characters_are_left_out_and_counted() {
        List<CsvRow> rows = Read("a,\"b\0\nc\0\",d\n\0\0e,f,g\nh,i,j\n");

        Assert.Equal(["a,\"b\nc\",d", "e,f,g", "h,i,j"], rows.Select(r => r.Text));
        Assert.Equal([2, 2, 0], rows.Select(r => r.NulCharacters));
    }

    private static List<CsvRow> Read(string text) {
        using CsvLines lines = new(new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(text))));
        List<CsvRow> rows = [];
        while (lines.NextRow(3, f => f[0].Length == 1) is { } row) {
            rows.Add(row);
        }

        return rows;
    }
}
