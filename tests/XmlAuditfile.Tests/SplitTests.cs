using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using XmlAuditfile.Memory;
using XmlAuditfile.Reading;
using Xunit;

namespace XmlAuditfile.Tests;

/// <summary>
/// A split audit file of complete files: every part is a valid audit file of its own, with the header, the company and
/// the master data repeated, and its own share of the transactions with the counts and totals of that share.
/// </summary>
public class SplitTests
{
    private const string Tail = "    </transactions>\n  </company>\n</auditfile>\n";

    private static readonly ReadOptions Unverified = new() { Mode = ReadMode.Unverified };

    /// <summary>Line count and debit and credit totals of the transaction lines in a piece of XML.</summary>
    private static string Totals(string xml)
    {
        var count = 0;
        decimal debit = 0;
        decimal credit = 0;
        foreach (Match line in Regex.Matches(xml, "<trLine>(.*?)</trLine>", RegexOptions.Singleline))
        {
            count++;
            var amount = decimal.Parse(Regex.Match(line.Groups[1].Value, "<amnt>([^<]*)</amnt>").Groups[1].Value, CultureInfo.InvariantCulture);
            if (line.Groups[1].Value.Contains("<amntTp>D</amntTp>", StringComparison.Ordinal))
            {
                debit += amount;
            }
            else
            {
                credit += amount;
            }
        }

        return string.Create(CultureInfo.InvariantCulture,
            $"      <linesCount>{count}</linesCount>\n      <totalDebit>{debit:0.00}</totalDebit>\n      <totalCredit>{credit:0.00}</totalCredit>\n");
    }

    /// <summary>
    /// The sample as two complete files: the first has the first transaction of journal V, the second repeats the header,
    /// the company and all master data (opening balance included) and has the rest: journal V again with its second
    /// transaction, journal M and the subledgers. Read as one, they are the sample.
    /// </summary>
    private static (string First, string Second) CompleteParts(string? secondCounts = null, Func<string, string>? secondMasterData = null)
    {
        var text = TestFiles.SampleText;
        var masterData = text.IndexOf("    <customersSuppliers>", StringComparison.Ordinal);
        var transactions = text.IndexOf("    <transactions>", StringComparison.Ordinal);
        var journal = text.IndexOf("      <journal>", StringComparison.Ordinal);
        var firstTransaction = text.IndexOf("        <transaction>", journal, StringComparison.Ordinal);
        var secondTransaction = text.IndexOf("        <transaction>", text.IndexOf("</transaction>", firstTransaction, StringComparison.Ordinal), StringComparison.Ordinal);
        var end = text.IndexOf("    </transactions>", StringComparison.Ordinal);

        var start = text[..masterData];
        var master = text[masterData..transactions];
        var journalHead = text[journal..firstTransaction];
        var first = $"{journalHead}{text[firstTransaction..secondTransaction]}      </journal>\n";
        var second = $"{journalHead}{text[secondTransaction..end]}";
        return (
            $"{start}{master}    <transactions>\n{Totals(first)}{first}{Tail}",
            $"{start}{(secondMasterData ?? (x => x))(master)}    <transactions>\n{secondCounts ?? Totals(second)}{second}{Tail}");
    }

    private static AuditfileSource FromParts((string First, string Second) parts)
    {
        var first = Encoding.UTF8.GetBytes(parts.First);
        var second = Encoding.UTF8.GetBytes(parts.Second);
        return AuditfileSource.FromFactories(("split.xaf", () => new MemoryStream(first)), ("split-2.xaf", () => new MemoryStream(second)));
    }

    /// <summary>Every row by its place in the tree (table and ordinal from the root down), with its values: independent of ids.</summary>
    private static Dictionary<string, List<string>> Tree(MemorySink sink, IEnumerable<string> tables)
    {
        var byId = tables.SelectMany(sink.Rows).ToDictionary(r => r.Id);
        var places = new Dictionary<long, string>();
        string PlaceOf(AuditfileRow row)
        {
            if (!places.TryGetValue(row.Id, out var place))
            {
                var parent = row.ParentId is { } id ? PlaceOf(byId[id]) : "";
                place = $"{parent}/{row.Table.Name}#{row.Ordinal}";
                places[row.Id] = place;
            }

            return place;
        }

        return byId.Values.ToDictionary(PlaceOf, r => r.Values.Select(ValueConverter.ToText).ToList(), StringComparer.Ordinal);
    }

    private static List<string> Codes(AuditfileReport report) => report.Diagnostics.Select(d => d.Code).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public async Task ASplitAuditfileOfCompleteFilesReadsAsTheWholeFile()
    {
        var whole = new MemorySink();
        var split = new MemorySink();
        var wholeReport = await Auditfile.ReadAsync(TestFiles.Source(TestFiles.Sample), whole, cancellationToken: TestContext.Current.CancellationToken);
        var report = await Auditfile.ReadAsync(FromParts(CompleteParts()), split, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(report.Loaded);
        Assert.Equal(2, report.Parts.Count);
        Assert.Equal(Codes(wholeReport), Codes(report));
        Assert.Equal(wholeReport.RowCounts, report.RowCounts);

        // The header and the company are those of the first part, with its counts and totals.
        var expected = Tree(whole, wholeReport.RowCounts.Keys);
        var actual = Tree(split, wholeReport.RowCounts.Keys);
        var company = expected.Keys.Single(p => p.EndsWith("/company#1", StringComparison.Ordinal));
        foreach (var name in new[] { "transactions_lines_count", "transactions_total_debit", "transactions_total_credit" })
        {
            var index = split.Rows("company")[0].Table.FindColumn(name)!.Index;
            expected[company][index] = actual[company][index];
        }

        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), actual.Keys.Order(StringComparer.Ordinal));
        foreach (var (place, values) in expected)
        {
            Assert.Equal(values, actual[place]);
        }

        Assert.Equal(3, split.Rows("company")[0].GetInteger("transactions_lines_count"));
        Assert.Equal([1, 2, 2], split.Rows("transaction").Select(r => r.Part));
    }

    [Fact]
    public async Task EachPartOfASplitAuditfileOfCompleteFilesIsCheckedAgainstItsOwnCountsAndTotals()
    {
        const string Counts = "      <linesCount>5</linesCount>\n      <totalDebit>0.00</totalDebit>\n      <totalCredit>0.00</totalCredit>\n";

        var report = await Auditfile.ValidateAsync(FromParts(CompleteParts(secondCounts: Counts)), cancellationToken: TestContext.Current.CancellationToken);

        var found = report.Diagnostics.Where(d => d.Code == "XAF-R002").ToList();
        Assert.Equal([2, 2, 2], found.Select(d => d.Part ?? 0));
        Assert.Contains("is 5, maar de regels geven 4", found[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MasterDataThatOnlyALaterPartHasIsAddedAndRepeatedMasterDataIsNot()
    {
        const string NewCustomer = "      <customerSupplier>\n        <custSupID>D9999</custSupID>\n        <custSupName>Nieuwe klant</custSupName>\n      </customerSupplier>\n";
        var parts = CompleteParts(secondMasterData: xml => xml.Replace("    </customersSuppliers>", NewCustomer + "    </customersSuppliers>", StringComparison.Ordinal));
        var whole = new MemorySink();
        var split = new MemorySink();
        await Auditfile.ReadAsync(TestFiles.Source(TestFiles.Sample), whole, cancellationToken: TestContext.Current.CancellationToken);

        var report = await Auditfile.ReadAsync(FromParts(parts), split, cancellationToken: TestContext.Current.CancellationToken);

        // The sample refers to the unknown customer D9999 (XAF-R003); the second part has it.
        Assert.Equal(["XAF-R001"], Codes(report));
        var customers = split.Rows("customers_suppliers_customer_supplier");
        Assert.Equal(whole.Rows("customers_suppliers_customer_supplier").Count + 1, customers.Count);
        Assert.Equal("D9999", customers[^1]["cust_sup_id"]);
        Assert.Equal(2, customers[^1].Part);
        foreach (var table in new[] { "ledger_account", "ob_line", "customers_suppliers_customer_supplier_street_address" })
        {
            Assert.Equal(whole.Rows(table).Count, split.Rows(table).Count);
        }
    }

    [Fact]
    public async Task CompletePartsReadFromSingleUseStreamsAreValidatedDuringLoading()
    {
        var (first, second) = CompleteParts();
        var whole = await Auditfile.ValidateAsync(TestFiles.Source(TestFiles.Sample), cancellationToken: TestContext.Current.CancellationToken);
        using var a = new MemoryStream(Encoding.UTF8.GetBytes(first));
        using var b = new MemoryStream(Encoding.UTF8.GetBytes(second));

        var report = await Auditfile.ReadAsync(AuditfileSource.FromStreams(("split.xaf", a), ("split-2.xaf", b)), new MemorySink(), cancellationToken: TestContext.Current.CancellationToken);

        // No XSD findings: every part is valid by itself. The findings of the sample are errors, so the verified load is aborted.
        Assert.Equal(Codes(whole).Append("XAF-S005").Order(StringComparer.Ordinal), Codes(report));
        Assert.Equal(whole.RowCounts, report.RowCounts);
    }

    [Fact]
    public void TheScanOfCompletePartsHasNoRowCountsInAdvance()
    {
        var report = Auditfile.Scan(FromParts(CompleteParts()), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(report.Schema!.HasRowCounts);
        Assert.Empty(report.RowCounts);
        Assert.Equal(2, report.Parts.Count);
        Assert.Empty(report.Diagnostics);
    }

    [Fact]
    public async Task ACompletePartThatIsNotValidByItselfStopsAVerifiedRead()
    {
        var (first, second) = CompleteParts();
        var invalid = Regex.Replace(second, "<companyName>[^<]*</companyName>", "");

        var report = await Auditfile.ReadAsync(FromParts((first, invalid)), new MemorySink(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(report.Loaded);
        Assert.Equal([("XAF-D001", 2)], report.Diagnostics.Select(d => (d.Code, d.Part ?? 0)));

        // Line numbers continue over the parts, as for continuation parts: the second part starts on the last line of the first.
        var line = invalid[..invalid.IndexOf("<taxRegistrationCountry>", StringComparison.Ordinal)].Count(c => c == '\n') + 1;
        Assert.Equal(first.Count(c => c == '\n') + line, report.Diagnostics[0].Line);
    }

    [Fact]
    public async Task ALaterPartWithAnotherRootElementOrNamespaceIsRefused()
    {
        var (first, second) = CompleteParts();
        var other = second.Replace("xmlns=\"http://www.auditfiles.nl/XAF/3.2\"", "xmlns=\"http://www.auditfiles.nl/XAF/4.0\"", StringComparison.Ordinal);

        foreach (var options in new[] { new ReadOptions(), Unverified })
        {
            var report = await Auditfile.ReadAsync(FromParts((first, other)), new MemorySink(), options, TestContext.Current.CancellationToken);

            Assert.False(report.Loaded);
            var found = report.Diagnostics.First(d => d.Code == "XAF-V005");
            Assert.Equal(2, found.Part);
            Assert.Contains("{http://www.auditfiles.nl/XAF/4.0}auditfile", found.Message, StringComparison.Ordinal);
        }

        var continuation = await Auditfile.ReadAsync(
            FromParts((first, "<!-- Vervolgbestand 2 van 2 -->\n<transaction/>\n")), new MemorySink(), Unverified, TestContext.Current.CancellationToken);
        Assert.Contains(continuation.Diagnostics, d => d.Code == "XAF-V005" && d.Part == 2);
    }

    [Fact]
    public async Task ALaterPartThatStartsWithItsRootElementIsRead()
    {
        // Without an XML declaration the root element starts on the last line of the part before, which ends with a line break.
        var (first, second) = CompleteParts();
        var whole = await Auditfile.ValidateAsync(TestFiles.Source(TestFiles.Sample), cancellationToken: TestContext.Current.CancellationToken);

        var report = await Auditfile.ValidateAsync(
            FromParts((first, second[second.IndexOf("<auditfile", StringComparison.Ordinal)..])), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Codes(whole), Codes(report));
        Assert.Equal(whole.RowCounts, report.RowCounts);
    }

    [Fact]
    public async Task TwoRootElementsInOnePartAreStillRefused()
    {
        var (first, second) = CompleteParts();
        var data = Encoding.UTF8.GetBytes(first + Regex.Replace(second, @"^<\?xml[^>]*\?>", ""));

        var report = await Auditfile.ReadAsync(
            AuditfileSource.FromFactory(() => new MemoryStream(data), "two.xaf"), new MemorySink(), Unverified, TestContext.Current.CancellationToken);

        Assert.False(report.Loaded);
        Assert.Equal("XAF-X001", report.Diagnostics[0].Code);
    }

    [Fact]
    public async Task TextOutsideTheRootElementOfAPartIsRefused()
    {
        var (first, second) = CompleteParts();

        var report = await Auditfile.ReadAsync(FromParts((first, "Vervolg\n" + second)), new MemorySink(), Unverified, TestContext.Current.CancellationToken);

        Assert.False(report.Loaded);
        Assert.Equal(("XAF-X001", 2), (report.Diagnostics[0].Code, report.Diagnostics[0].Part ?? 0));
    }
}
