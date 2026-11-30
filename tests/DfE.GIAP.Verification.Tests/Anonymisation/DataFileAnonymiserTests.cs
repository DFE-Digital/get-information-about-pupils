using System.Text;
using DfE.GIAP.Verification.Anonymisation;

namespace DfE.GIAP.Verification.Tests.Anonymisation;

public sealed class DataFileAnonymiserTests : IDisposable
{
    private static readonly FolderClassification _classification = new(
        "PupilMatchingRef",
        ["GENDER", "SEX"],
        new Dictionary<string, ColumnTransform>(StringComparer.OrdinalIgnoreCase)
        {
            ["PupilMatchingRef"] = ColumnTransform.Pmr,
            ["UPN"] = ColumnTransform.Upn,
            ["SURNAME"] = ColumnTransform.Surname,
            ["FORENAMES"] = ColumnTransform.Forename,
            ["DOB"] = ColumnTransform.Dob,
            ["GENDER"] = ColumnTransform.Keep,
            ["SEX"] = ColumnTransform.Keep,
            ["LA"] = ColumnTransform.Keep,
            ["NOTE"] = ColumnTransform.Keep
        });

    private readonly ValueAnonymiser _values = new(ValueAnonymiserTests.Key, ValueAnonymiserTests.PmrFormats, ValueAnonymiserTests.Names);

    public void Dispose() => _values.Dispose();

    [Fact]
    public void Anonymise_ReplacesOnlyTheClassifiedValues_AndKeepsEveryOtherByte()
    {
        byte[] input = [
            0xEF, 0xBB, 0xBF,
            .. Encoding.UTF8.GetBytes(
                "PupilMatchingRef\tUPN\tSURNAME\tFORENAMES\tDOB\tGENDER\tLA\tNOTE\r\n" +
                "M891313215015\tP000000000001\t\"Gilby\"\t Skylar \t20/10/2008\tM\t937\t\"a\ttab, \"\"quote\"\" and\nline\"\r\n" +
                "B909250813237\tNULL\t\t\t\tF\t938\t\n")
        ];

        string output = Anonymise(input, out int rows);
        string[] lines = output.Split("\r\n");

        Assert.Equal(2, rows);
        Assert.StartsWith("﻿PupilMatchingRef\tUPN\tSURNAME\tFORENAMES\tDOB\tGENDER\tLA\tNOTE", output, StringComparison.Ordinal);
        Assert.Matches("^[A-Z]{2}[0-9]{11}\t[A-Z][0-9]{12}\t\"[A-Z][a-z]+\"\t [A-Z][a-z]+ \t(1[3-9]|2[0-9]|3[01])/10/2008\tM\t937\t\"a\ttab, \"\"quote\"\" and\nline\"$", lines[1]);
        Assert.Matches("^[A-Z]{2}[0-9]{11}\tNULL\t\t\t\tF\t938\t\n$", lines[2]);
        Assert.DoesNotContain("M891313215015", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Gilby", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Skylar", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GENDER")]
    // A later year's files name the column differently
    [InlineData("SEX")]
    public void Anonymise_ChoosesForenamesFromWhicheverSexColumnTheFileHas(string sexColumn)
    {
        string rows = string.Concat(Enumerable.Range(0, 20).Select(i => $"M8913132150{i:00}\tForename{i}\tF\n"));
        byte[] input = Encoding.UTF8.GetBytes($"PupilMatchingRef\tFORENAMES\t{sexColumn}\n{rows}");

        string[] forenames = [.. Anonymise(input, out _).Split('\n').Skip(1).Where(l => l.Length > 0).Select(l => l.Split('\t')[1])];

        Assert.Equal(20, forenames.Length);
        Assert.All(forenames, f => Assert.Contains(f, ValueAnonymiserTests.Names.FemaleForenames));
    }

    [Fact]
    public void Anonymise_ColumnsThatArentClassified_Throws_NamingThem()
    {
        byte[] input = Encoding.UTF8.GetBytes("PupilMatchingRef\tAddress1\n");

        AnonymisationException exception = Assert.Throws<AnonymisationException>(() => Anonymise(input, out _));

        Assert.Contains("'Address1'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Anonymise_ARowWithMoreValuesThanTheHeader_Throws()
    {
        byte[] input = Encoding.UTF8.GetBytes("PupilMatchingRef\tLA\nM891313215015\t937\tGilby\n");

        Assert.Throws<AnonymisationException>(() => Anonymise(input, out _));
    }

    [Fact]
    public void Anonymise_AReplacedValueThatsAlsoInAKeptColumn_Throws_WithoutTheValue()
    {
        byte[] input = Encoding.UTF8.GetBytes("PupilMatchingRef\tSURNAME\tNOTE\nM891313215015\tGilby\tgilby\n");

        AnonymisationException exception = Assert.Throws<AnonymisationException>(() => Anonymise(input, out _));

        Assert.Equal("Row 1 would still have the real value of 'SURNAME', in 'NOTE'. It's shaped `aaaaa`, and wasn't replaced in 'NOTE'.", exception.Message);
        Assert.DoesNotContain("ilby", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("O'Neill-Smith", "A'Aaaaa-Aaaaa")]
    [InlineData("José 2", "AaaX 9")]
    [InlineData("Smith ", "Aaaaa\\u00A0")]
    public void Describe_ShowsTheShapeWithoutTheLetters(string value, string shape) =>
        Assert.Equal(shape, DataFileAnonymiser.Describe(value));

    [Fact]
    public void Anonymise_NeverReplacesANameWithAnotherOfTheRowsRealNames()
    {
        // Real forenames that are also surnames: with only 5 surnames, many pupils would otherwise be given their
        // real forename as their fake surname
        string[] surnames = [.. ValueAnonymiserTests.Names.Surnames];
        string rows = string.Concat(Enumerable.Range(0, 100).Select(i => $"M8913132150{i:00}\t{surnames[i % surnames.Length]}\t{surnames[(i / 5) % surnames.Length]}\n"));
        byte[] input = Encoding.UTF8.GetBytes($"PupilMatchingRef\tSURNAME\tFORENAMES\n{rows}");

        string[] lines = [.. Anonymise(input, out int written).Split('\n').Skip(1).Where(l => l.Length > 0)];

        Assert.Equal(100, written);
        Assert.All(lines.Zip(rows.Split('\n')), pair =>
        {
            string[] fake = pair.First.Split('\t');
            string[] real = pair.Second.Split('\t');
            Assert.DoesNotContain(fake[1], new[] { real[1], real[2] });
            Assert.DoesNotContain(fake[2], new[] { real[1], real[2] });
        });
    }

    [Theory]
    // A pupil called Autumn in the autumn census
    [InlineData("CensusTerm", true)]
    // The same in a kept column that isn't a code column still stops the run
    [InlineData("NOTE", false)]
    public void Anonymise_ARealNameInACodeColumn_IsntChecked(string column, bool allowed)
    {
        FolderClassification classification = new(
            "PupilMatchingRef",
            [],
            new Dictionary<string, ColumnTransform>(StringComparer.OrdinalIgnoreCase)
            {
                ["PupilMatchingRef"] = ColumnTransform.Pmr,
                ["Forename"] = ColumnTransform.Forename,
                ["CensusTerm"] = ColumnTransform.Keep,
                ["NOTE"] = ColumnTransform.Keep
            },
            ["CensusTerm"]);
        byte[] input = Encoding.UTF8.GetBytes($"PupilMatchingRef\tForename\t{column}\nM891313215015\tAutumn\tAutumn\n");

        void Anonymise() => new DataFileAnonymiser(_values).Anonymise(new MemoryStream(input), new MemoryStream(), classification);

        if (allowed)
        {
            Anonymise();
        }
        else
        {
            Assert.Throws<AnonymisationException>(Anonymise);
        }
    }

    [Theory]
    // An invalid UPN that's only a short number, and a name that's only a number, aren't identifying; a value
    // elsewhere in the row can match them by chance
    [InlineData("PupilMatchingRef\tUPN\tLA\nM891313215015\t937\t937\n")]
    [InlineData("PupilMatchingRef\tSURNAME\tLA\nM891313215015\t937\t937\n")]
    // A forename that's only an initial, and the pupil's sex
    [InlineData("PupilMatchingRef\tFORENAMES\tGENDER\nM891313215015\tF\tF\n")]
    // A surname that's only hyphens, as in a census file, which the name replacer leaves as it is
    [InlineData("PupilMatchingRef\tSURNAME\tLA\nM891313215015\t---------------------------------\t937\n")]
    public void Anonymise_AShortNumberInAnIdentifierOrNameColumn_IsntChecked(string input) =>
        Assert.Equal(1, Anonymise(Encoding.UTF8.GetBytes(input), out _).Split('\n').Length - 2);

    [Fact]
    public void Anonymise_ALongNumberInAnIdentifierColumn_IsChecked()
    {
        // Ten digits could be a ULN
        byte[] input = Encoding.UTF8.GetBytes("PupilMatchingRef\tUPN\tNOTE\nM891313215015\t1234567890\t1234567890\n");

        AnonymisationException exception = Assert.Throws<AnonymisationException>(() => Anonymise(input, out _));

        Assert.Equal("Row 1 would still have the real value of 'UPN', in 'NOTE'. It's shaped `9999999999`, and wasn't replaced in 'NOTE'.", exception.Message);
    }

    [Fact]
    public void Anonymise_ACandidateNumberThatMatchesAnotherValueInItsRow_IsAllowed()
    {
        FolderClassification classification = new(
            "PupilMatchingRef",
            [],
            new Dictionary<string, ColumnTransform>(StringComparer.OrdinalIgnoreCase)
            {
                ["PupilMatchingRef"] = ColumnTransform.Pmr,
                ["CANDNO"] = ColumnTransform.CandidateNumber,
                ["SCORE"] = ColumnTransform.Keep
            });
        // Every 1-digit candidate number, with every score, so some fake candidate numbers match their own real one
        // or the row's score
        string rows = string.Concat(Enumerable.Range(0, 100).Select(i => $"M8913132150{i:00}\t{i % 10}\t{i / 10}\n"));
        byte[] input = Encoding.UTF8.GetBytes($"PupilMatchingRef\tCANDNO\tSCORE\n{rows}");

        using MemoryStream output = new();
        int written = new DataFileAnonymiser(_values).Anonymise(new MemoryStream(input), output, classification);

        Assert.Equal(100, written);
        string[] candidateNumbers = [.. Encoding.UTF8.GetString(output.ToArray()).Split('\n').Skip(1).Where(l => l.Length > 0).Select(l => l.Split('\t')[1])];
        Assert.All(candidateNumbers, c => Assert.Matches("^[0-9]$", c));
    }

    [Fact]
    public void Anonymise_AnEmptyFile_WritesNothing()
    {
        Assert.Equal(string.Empty, Anonymise([], out int rows));
        Assert.Equal(0, rows);
    }

    private string Anonymise(byte[] input, out int rows)
    {
        using MemoryStream output = new();
        rows = new DataFileAnonymiser(_values).Anonymise(new MemoryStream(input), output, _classification);
        return Encoding.UTF8.GetString(output.ToArray());
    }
}
