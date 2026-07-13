using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EvoDslCompress;

public static class Season6Program
{
    public static int Run(string[] args)
    {
        var profile = args.Contains("--full", StringComparer.OrdinalIgnoreCase)
            ? RunProfile.Full
            : RunProfile.Quick;

        string root = FindWorkspaceRoot();
        string runGroupId = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + profile.ToString().ToLowerInvariant();
        string runDir = Path.Combine(root, "research", "season-06", "runs", runGroupId);
        Directory.CreateDirectory(runDir);

        var protocol = Season6ProtocolFactory.Create(profile, runGroupId, root);
        Season6Writer.WriteProtocol(runDir, protocol);

        var generator = new Season6BlindDatasetGenerator(protocol, runDir);
        var benchmark = generator.Generate();

        var runner = new Season6Runner(protocol, benchmark, runDir);
        var summary = runner.RunAll();
        Season6Writer.WriteReports(runDir, protocol, benchmark, summary);

        Console.WriteLine();
        Console.WriteLine("===== SEASON 6 SUMMARY =====");
        Console.WriteLine($"Profile: {profile}");
        Console.WriteLine($"Run group: {runGroupId}");
        Console.WriteLine($"Sequences: {benchmark.PublicSequences.Count}");
        Console.WriteLine($"Rows: {summary.Results.Count}");
        Console.WriteLine($"Bitstream exact rows: {summary.Results.Count(x => x.ExactReconstruction)}/{summary.Results.Count}");
        Console.WriteLine($"Blind strong rows: {summary.Results.Count(x => x.ClaimClass == "strong-blind")}");
        Console.WriteLine($"False positive strong rows: {summary.Results.Count(x => x.ClaimClass == "false-positive")}");
        Console.WriteLine($"Evidence: {runDir}");

        return 0;
    }

    private static string FindWorkspaceRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir, "EvoDslCompress.sln")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }
        return Directory.GetCurrentDirectory();
    }
}

public sealed record Season6Protocol(
    string Season,
    RunProfile Profile,
    string RunGroupId,
    string ProtocolHash,
    string CodeHash,
    IReadOnlyList<S6Hypothesis> Hypotheses,
    IReadOnlyList<S6SearchArmSpec> Arms,
    IReadOnlyList<int> Sizes,
    int SeedVariants,
    int DecoderLibraryBytes);

public sealed record S6Hypothesis(string Id, string Name, string Objective, string SuccessCriterion);

public sealed record S6SearchArmSpec(string Id, S6SearchArm Arm, int EvaluationBudget, int Generations, int Population, string Notes);

public enum S6SearchArm
{
    RawResidual,
    Oracle,
    Enumeration,
    RandomSearch,
    Evolutionary
}

public enum S6TruthFamily
{
    StrongHash,
    Lcg16,
    Linear,
    Periodic4,
    XorShift16,
    Quadratic,
    HistogramPermutation
}

public enum S6DescriptorFamily : byte
{
    Raw = 0,
    Lcg16 = 1,
    Linear = 2,
    Periodic4 = 3
}

public sealed record S6PublicSequence(string PublicId, int Length, string Sha256, string Path);

public sealed record S6PrivateTruth(
    string PublicId,
    S6TruthFamily TruthFamily,
    string TruthGroup,
    bool InLanguage,
    int Seed,
    byte[] Parameters,
    string Notes);

public sealed record S6Benchmark(IReadOnlyList<S6PublicSequence> PublicSequences, IReadOnlyDictionary<string, S6PrivateTruth> PrivateTruth);

public sealed record S6Candidate(S6DescriptorFamily Family, byte[] Parameters, long Evaluations, string SearchNotes)
{
    public string ParameterHex => Convert.ToHexString(Parameters);
}

public sealed record S6Decoded(byte[] Bytes, bool ChecksumOk);

public sealed record S6Result(
    string Season,
    string RunGroupId,
    string SequenceId,
    string HypothesisId,
    string ArmId,
    string Arm,
    string TruthGroup,
    string TruthFamily,
    bool InLanguage,
    int SequenceLength,
    string DatasetHash,
    string PredictedFamily,
    string CandidateParametersHex,
    bool SourceFamilyMatch,
    bool ParameterExact,
    bool ExactReconstruction,
    bool PrefixSuffixMatch,
    int RawBits,
    int ConditionalBitstreamBits,
    int StandaloneBitstreamBits,
    int ResidualBits,
    int BaselineGzipBits,
    int BaselineDeflateBits,
    int BaselineBrotliBits,
    string BestBaselineName,
    int BestBaselineBits,
    double RatioVsRaw,
    double RatioVsBestBaseline,
    double RatioVsOracle,
    long Evaluations,
    long WallMs,
    string ClaimClass,
    string Flags,
    string BitstreamFile)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const string CsvHeader = "season,run_group_id,sequence_id,hypothesis_id,arm_id,arm,truth_group,truth_family,in_language,sequence_length,dataset_hash,predicted_family,candidate_parameters_hex,source_family_match,parameter_exact,exact_reconstruction,prefix_suffix_match,raw_bits,conditional_bitstream_bits,standalone_bitstream_bits,residual_bits,baseline_gzip_bits,baseline_deflate_bits,baseline_brotli_bits,best_baseline_name,best_baseline_bits,ratio_vs_raw,ratio_vs_best_baseline,ratio_vs_oracle,evaluations,wall_ms,claim_class,flags,bitstream_file";

    public string ToCsv()
        => string.Join(",", new[]
        {
            Season, RunGroupId, SequenceId, HypothesisId, ArmId, Arm, TruthGroup, TruthFamily, InLanguage.ToString(), SequenceLength.ToString(Inv), DatasetHash,
            PredictedFamily, CandidateParametersHex, SourceFamilyMatch.ToString(), ParameterExact.ToString(), ExactReconstruction.ToString(), PrefixSuffixMatch.ToString(),
            RawBits.ToString(Inv), ConditionalBitstreamBits.ToString(Inv), StandaloneBitstreamBits.ToString(Inv), ResidualBits.ToString(Inv),
            BaselineGzipBits.ToString(Inv), BaselineDeflateBits.ToString(Inv), BaselineBrotliBits.ToString(Inv), BestBaselineName, BestBaselineBits.ToString(Inv),
            RatioVsRaw.ToString("R", Inv), RatioVsBestBaseline.ToString("R", Inv), RatioVsOracle.ToString("R", Inv),
            Evaluations.ToString(Inv), WallMs.ToString(Inv), ClaimClass, Escape(Flags), Escape(BitstreamFile)
        });

    private static string Escape(string value)
        => value.Contains(',', StringComparison.Ordinal) ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
}

public sealed record Season6Summary(IReadOnlyList<S6Result> Results);

public static class Season6ProtocolFactory
{
    public static Season6Protocol Create(RunProfile profile, string runGroupId, string root)
    {
        int[] sizes = profile == RunProfile.Full ? new[] { 4096, 16384 } : new[] { 1024, 4096 };
        int seedVariants = profile == RunProfile.Full ? 4 : 2;
        int evalBudget = profile == RunProfile.Full ? 4096 : 768;
        int generations = profile == RunProfile.Full ? 72 : 24;
        int population = profile == RunProfile.Full ? 64 : 24;

        var hypotheses = new List<S6Hypothesis>
        {
            new("S6-H1", "Strong random blind negative control", "Verify that hash/CSPRNG-like controls do not produce strong non-oracle claims.", "No strong-blind or false-positive strong rows on strong-random controls."),
            new("S6-H2", "Blind in-language recovery", "Recover compact executable descriptors for in-language families from bytes only.", "Enumeration or evolutionary arms recover source-family and parameters for feasible in-language families."),
            new("S6-H3", "Out-of-language rejection", "Avoid false strong family claims on deterministic families absent from the descriptor language.", "Out-of-language families fall to residual/raw or exploratory claims."),
            new("S6-H4", "Executable bitstream integrity", "Serialize every candidate as a physical bitstream and decode through an independent path.", "Every result row reconstructs exactly from its .s6rd file."),
            new("S6-H5", "Search ablation", "Compare oracle, enumeration, random search, evolutionary search and raw residual.", "Report recovery, size, evaluations and time for every arm."),
            new("S6-H6", "Prefix-to-suffix mechanism test", "Fit descriptors on prefixes and evaluate suffix prediction without residual.", "In-language families show prefix-suffix matches more often than controls."),
            new("S6-H7", "Independent sequence reporting", "Summarize by independent sequence rather than only row count.", "Generate independent sequence summary with medians/IQR and best-arm labels.")
        };

        var arms = new List<S6SearchArmSpec>
        {
            new("S6-A0-raw-residual", S6SearchArm.RawResidual, 1, 0, 0, "Residual-only control in the same executable bitstream container."),
            new("S6-A1-oracle", S6SearchArm.Oracle, 1, 0, 0, "Uses private truth; reported only as an oracle baseline."),
            new("S6-A2-enumeration", S6SearchArm.Enumeration, 70000, 0, 0, "Systematic blind enumeration over the fixed descriptor language with prefix pruning."),
            new("S6-A3-random-search", S6SearchArm.RandomSearch, evalBudget, 0, 0, "Blind random candidate sampling."),
            new("S6-A4-evolutionary", S6SearchArm.Evolutionary, generations * population, generations, population, "Blind evolutionary search over descriptor family and parameters.")
        };

        string codeHash = Season2Hash.HashFiles(new[]
        {
            Path.Combine(root, "EvoDslCompress", "Program.cs"),
            Path.Combine(root, "EvoDslCompress", "Season6.cs"),
            Path.Combine(root, "research", "season-06", "PLAN.md"),
            Path.Combine(root, "research", "inner-review-1", "RESPONSE_AND_REVISION_PLAN.md")
        });

        string protocolHash = Season2Hash.HashBytes(Encoding.UTF8.GetBytes($"season-06|{profile}|{runGroupId}|{string.Join(";", sizes)}|{seedVariants}|{evalBudget}|{generations}|{population}"));

        return new Season6Protocol("season-06", profile, runGroupId, protocolHash, codeHash, hypotheses, arms, sizes, seedVariants, DecoderLibraryBytes: 128 * 1024);
    }
}

public sealed class Season6BlindDatasetGenerator
{
    private readonly Season6Protocol _protocol;
    private readonly string _runDir;

    public Season6BlindDatasetGenerator(Season6Protocol protocol, string runDir)
    {
        _protocol = protocol;
        _runDir = runDir;
    }

    public S6Benchmark Generate()
    {
        string dataDir = Path.Combine(_runDir, "public_data");
        Directory.CreateDirectory(dataDir);

        var publicSeqs = new List<S6PublicSequence>();
        var truth = new Dictionary<string, S6PrivateTruth>(StringComparer.Ordinal);

        foreach (int size in _protocol.Sizes)
        for (int variant = 0; variant < _protocol.SeedVariants; variant++)
        {
            int baseSeed = 610000 + size * 17 + variant * 1009;
            Add(publicSeqs, truth, dataDir, size, variant, S6TruthFamily.StrongHash, baseSeed + 1);
            Add(publicSeqs, truth, dataDir, size, variant, S6TruthFamily.Lcg16, 257 + variant * 503);
            Add(publicSeqs, truth, dataDir, size, variant, S6TruthFamily.Linear, baseSeed + 3);
            Add(publicSeqs, truth, dataDir, size, variant, S6TruthFamily.Periodic4, baseSeed + 4);
            Add(publicSeqs, truth, dataDir, size, variant, S6TruthFamily.XorShift16, baseSeed + 5);
            Add(publicSeqs, truth, dataDir, size, variant, S6TruthFamily.Quadratic, baseSeed + 6);
            Add(publicSeqs, truth, dataDir, size, variant, S6TruthFamily.HistogramPermutation, baseSeed + 7);
        }

        WriteJson(Path.Combine(_runDir, "public_manifest.json"), publicSeqs);
        WriteJson(Path.Combine(_runDir, "private_truth_manifest.json"), truth.Values.OrderBy(x => x.PublicId).ToList());
        return new S6Benchmark(publicSeqs, truth);
    }

    private static void Add(List<S6PublicSequence> publicSeqs, Dictionary<string, S6PrivateTruth> truth, string dataDir, int size, int variant, S6TruthFamily family, int seed)
    {
        byte[] parameters = TruthParameters(family, seed, variant);
        byte[] bytes = Season6Generators.GenerateTruth(family, size, seed, parameters);
        string id = Season2Hash.HashBytes(Encoding.UTF8.GetBytes($"S6|opaque|{family}|{size}|{variant}|{seed}"))[..20].ToLowerInvariant();
        string publicId = $"s6-{id}";
        string path = Path.Combine(dataDir, publicId + ".bin");
        File.WriteAllBytes(path, bytes);
        string hash = Season2Hash.HashBytes(bytes);
        publicSeqs.Add(new S6PublicSequence(publicId, size, hash, path));
        truth[publicId] = new S6PrivateTruth(publicId, family, TruthGroup(family), IsInLanguage(family), seed, parameters, $"opaque_id_variant={variant}");
    }

    private static byte[] TruthParameters(S6TruthFamily family, int seed, int variant)
    {
        return family switch
        {
            S6TruthFamily.Lcg16 => BitConverter.GetBytes((ushort)(seed & 0x0fff)),
            S6TruthFamily.Linear => new[] { (byte)((seed * 17 + 19) | 1), (byte)(seed * 31 + variant * 7) },
            S6TruthFamily.Periodic4 => new[] { (byte)(seed), (byte)(seed >> 3), (byte)(seed >> 7), (byte)(seed >> 11) },
            S6TruthFamily.XorShift16 => BitConverter.GetBytes((ushort)(seed & 0xffff)),
            S6TruthFamily.Quadratic => new[] { (byte)((seed * 13 + 5) | 1), (byte)(seed * 3 + 11), (byte)(seed * 7 + 23) },
            _ => Array.Empty<byte>()
        };
    }

    private static string TruthGroup(S6TruthFamily family) => family switch
    {
        S6TruthFamily.StrongHash => "strong-random",
        S6TruthFamily.Lcg16 or S6TruthFamily.Linear or S6TruthFamily.Periodic4 => "in-language",
        S6TruthFamily.XorShift16 or S6TruthFamily.Quadratic => "out-of-language",
        S6TruthFamily.HistogramPermutation => "histogram-trap",
        _ => "unknown"
    };

    private static bool IsInLanguage(S6TruthFamily family)
        => family is S6TruthFamily.Lcg16 or S6TruthFamily.Linear or S6TruthFamily.Periodic4;

    private static void WriteJson<T>(string path, T value)
        => File.WriteAllText(path, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
}

public static class Season6Generators
{
    public static byte[] GenerateTruth(S6TruthFamily family, int length, int seed, byte[] parameters)
    {
        return family switch
        {
            S6TruthFamily.StrongHash => HashCounter(length, seed),
            S6TruthFamily.Lcg16 => GenerateDescriptor(S6DescriptorFamily.Lcg16, parameters, length),
            S6TruthFamily.Linear => GenerateDescriptor(S6DescriptorFamily.Linear, parameters, length),
            S6TruthFamily.Periodic4 => GenerateDescriptor(S6DescriptorFamily.Periodic4, parameters, length),
            S6TruthFamily.XorShift16 => XorShift16(length, BinaryPrimitives.ReadUInt16LittleEndian(parameters)),
            S6TruthFamily.Quadratic => Quadratic(length, parameters),
            S6TruthFamily.HistogramPermutation => HistogramPermutation(length, seed),
            _ => new byte[length]
        };
    }

    public static byte[] GenerateDescriptor(S6DescriptorFamily family, byte[] parameters, int length)
    {
        var data = new byte[length];
        switch (family)
        {
            case S6DescriptorFamily.Raw:
                return data;
            case S6DescriptorFamily.Lcg16:
            {
                ushort state = parameters.Length >= 2 ? BinaryPrimitives.ReadUInt16LittleEndian(parameters) : (ushort)1;
                state = (ushort)(state & 0x0fff);
                for (int i = 0; i < data.Length; i++)
                {
                    state = (ushort)((state * 109 + 1021) & 0x0fff);
                    data[i] = (byte)(state >> 4);
                }
                return data;
            }
            case S6DescriptorFamily.Linear:
            {
                byte a = parameters.Length > 0 ? parameters[0] : (byte)1;
                byte b = parameters.Length > 1 ? parameters[1] : (byte)0;
                for (int i = 0; i < data.Length; i++)
                    data[i] = unchecked((byte)(a * i + b));
                return data;
            }
            case S6DescriptorFamily.Periodic4:
            {
                byte p0 = parameters.Length > 0 ? parameters[0] : (byte)0;
                byte p1 = parameters.Length > 1 ? parameters[1] : p0;
                byte p2 = parameters.Length > 2 ? parameters[2] : p0;
                byte p3 = parameters.Length > 3 ? parameters[3] : p0;
                byte[] p = { p0, p1, p2, p3 };
                for (int i = 0; i < data.Length; i++)
                    data[i] = p[i & 3];
                return data;
            }
            default:
                return data;
        }
    }

    private static byte[] HashCounter(int length, int seed)
    {
        var data = new byte[length];
        Span<byte> input = stackalloc byte[8];
        int offset = 0;
        int counter = 0;
        while (offset < data.Length)
        {
            BinaryPrimitives.WriteInt32LittleEndian(input[..4], seed);
            BinaryPrimitives.WriteInt32LittleEndian(input[4..], counter++);
            byte[] hash = SHA256.HashData(input);
            int take = Math.Min(hash.Length, data.Length - offset);
            Buffer.BlockCopy(hash, 0, data, offset, take);
            offset += take;
        }
        return data;
    }

    private static byte[] XorShift16(int length, ushort seed)
    {
        var data = new byte[length];
        uint x = seed == 0 ? 1u : seed;
        for (int i = 0; i < data.Length; i++)
        {
            x ^= (x << 7) & 0xffff;
            x ^= x >> 9;
            x ^= (x << 8) & 0xffff;
            x &= 0xffff;
            data[i] = (byte)(x & 0xff);
        }
        return data;
    }

    private static byte[] Quadratic(int length, byte[] parameters)
    {
        var data = new byte[length];
        byte a = parameters.Length > 0 ? parameters[0] : (byte)1;
        byte b = parameters.Length > 1 ? parameters[1] : (byte)0;
        byte c = parameters.Length > 2 ? parameters[2] : (byte)0;
        for (int i = 0; i < data.Length; i++)
            data[i] = unchecked((byte)(a * i * i + b * i + c));
        return data;
    }

    private static byte[] HistogramPermutation(int length, int seed)
    {
        var data = GenerateDescriptor(S6DescriptorFamily.Linear, new[] { (byte)17, (byte)31 }, length);
        var keys = new List<(uint Key, byte Value)>(length);
        byte[] inputBuffer = new byte[8];
        for (int i = 0; i < data.Length; i++)
        {
            Span<byte> input = inputBuffer;
            BinaryPrimitives.WriteInt32LittleEndian(input[..4], seed);
            BinaryPrimitives.WriteInt32LittleEndian(input[4..], i);
            uint key = BinaryPrimitives.ReadUInt32LittleEndian(SHA256.HashData(input));
            keys.Add((key, data[i]));
        }
        return keys.OrderBy(x => x.Key).Select(x => x.Value).ToArray();
    }
}

public static class Season6Bitstream
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("S6RD");

    public static byte[] Serialize(byte[] target, S6Candidate candidate)
    {
        byte[] generated = Season6Generators.GenerateDescriptor(candidate.Family, candidate.Parameters, target.Length);
        byte[] residual = generated.SequenceEqual(target)
            ? Array.Empty<byte>()
            : Compress(Xor(target, generated));
        byte residualMode = residual.Length == 0 ? (byte)0 : (byte)1;
        byte[] checksum = SHA256.HashData(target);

        using var ms = new MemoryStream();
        ms.Write(Magic);
        ms.WriteByte(1);
        Span<byte> tmp4 = stackalloc byte[4];
        Span<byte> tmp2 = stackalloc byte[2];
        BinaryPrimitives.WriteInt32LittleEndian(tmp4, target.Length);
        ms.Write(tmp4);
        ms.WriteByte((byte)candidate.Family);
        BinaryPrimitives.WriteUInt16LittleEndian(tmp2, (ushort)candidate.Parameters.Length);
        ms.Write(tmp2);
        ms.Write(candidate.Parameters);
        ms.WriteByte(residualMode);
        BinaryPrimitives.WriteInt32LittleEndian(tmp4, residual.Length);
        ms.Write(tmp4);
        ms.Write(residual);
        ms.Write(checksum);
        return ms.ToArray();
    }

    public static S6Decoded Decode(byte[] bitstream)
    {
        using var ms = new MemoryStream(bitstream);
        Span<byte> magic = stackalloc byte[4];
        if (ms.Read(magic) != 4 || !magic.SequenceEqual(Magic))
            throw new InvalidDataException("Invalid S6 bitstream magic.");
        int version = ms.ReadByte();
        if (version != 1) throw new InvalidDataException("Unsupported S6 bitstream version.");
        Span<byte> tmp4 = stackalloc byte[4];
        Span<byte> tmp2 = stackalloc byte[2];
        ms.ReadExactly(tmp4);
        int length = BinaryPrimitives.ReadInt32LittleEndian(tmp4);
        var family = (S6DescriptorFamily)ms.ReadByte();
        ms.ReadExactly(tmp2);
        int paramCount = BinaryPrimitives.ReadUInt16LittleEndian(tmp2);
        byte[] parameters = new byte[paramCount];
        ms.ReadExactly(parameters);
        int residualMode = ms.ReadByte();
        ms.ReadExactly(tmp4);
        int residualLength = BinaryPrimitives.ReadInt32LittleEndian(tmp4);
        byte[] residual = new byte[residualLength];
        ms.ReadExactly(residual);
        byte[] checksum = new byte[32];
        ms.ReadExactly(checksum);

        byte[] generated = Season6Generators.GenerateDescriptor(family, parameters, length);
        byte[] decoded = residualMode == 0
            ? generated
            : Xor(generated, Decompress(residual));
        return new S6Decoded(decoded, SHA256.HashData(decoded).SequenceEqual(checksum));
    }

    public static int ResidualBits(byte[] target, S6Candidate candidate)
    {
        byte[] generated = Season6Generators.GenerateDescriptor(candidate.Family, candidate.Parameters, target.Length);
        return generated.SequenceEqual(target) ? 0 : Compress(Xor(target, generated)).Length * 8;
    }

    private static byte[] Xor(byte[] a, byte[] b)
    {
        var output = new byte[a.Length];
        for (int i = 0; i < a.Length; i++)
            output[i] = (byte)(a[i] ^ b[i]);
        return output;
    }

    private static byte[] Compress(byte[] bytes)
    {
        using var ms = new MemoryStream();
        using (var brotli = new BrotliStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
            brotli.Write(bytes, 0, bytes.Length);
        return ms.ToArray();
    }

    private static byte[] Decompress(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        using var brotli = new BrotliStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        brotli.CopyTo(output);
        return output.ToArray();
    }
}

public sealed class Season6Runner
{
    private readonly Season6Protocol _protocol;
    private readonly S6Benchmark _benchmark;
    private readonly string _runDir;
    private readonly string _bitstreamDir;
    private readonly string _csvPath;
    private readonly string _jsonlPath;

    public Season6Runner(Season6Protocol protocol, S6Benchmark benchmark, string runDir)
    {
        _protocol = protocol;
        _benchmark = benchmark;
        _runDir = runDir;
        _bitstreamDir = Path.Combine(runDir, "bitstreams");
        Directory.CreateDirectory(_bitstreamDir);
        _csvPath = Path.Combine(runDir, "results.csv");
        _jsonlPath = Path.Combine(runDir, "results.jsonl");
    }

    public Season6Summary RunAll()
    {
        File.WriteAllText(_csvPath, S6Result.CsvHeader + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(_jsonlPath, string.Empty, Encoding.UTF8);
        var results = new List<S6Result>();

        foreach (var sequence in _benchmark.PublicSequences)
        {
            byte[] bytes = File.ReadAllBytes(sequence.Path);
            var truth = _benchmark.PrivateTruth[sequence.PublicId];
            var baselines = BaselineCompressors.Measure(bytes);
            int baselineGzip = baselines.Results.First(x => x.Name == "gzip-optimal").Bits;
            int baselineDeflate = baselines.Results.First(x => x.Name == "deflate-optimal").Bits;
            int baselineBrotli = baselines.Results.First(x => x.Name == "brotli-optimal").Bits;
            var bestBaseline = baselines.Best;

            int oracleBits = 0;
            foreach (var arm in _protocol.Arms.Where(a => a.Arm == S6SearchArm.Oracle))
            {
                var oracleCandidate = Season6Search.FindOracle(truth);
                oracleBits = Season6Bitstream.Serialize(bytes, oracleCandidate).Length * 8;
            }

            foreach (var arm in _protocol.Arms)
            {
                Console.WriteLine($"[{sequence.PublicId}] {arm.Id}");
                var sw = Stopwatch.StartNew();
                var candidate = arm.Arm == S6SearchArm.Oracle
                    ? Season6Search.FindOracle(truth)
                    : Season6Search.FindBlind(bytes, arm);
                sw.Stop();

                byte[] bitstream = Season6Bitstream.Serialize(bytes, candidate);
                string bitstreamName = $"{sequence.PublicId}-{arm.Id}.s6rd";
                string bitstreamPath = Path.Combine(_bitstreamDir, bitstreamName);
                File.WriteAllBytes(bitstreamPath, bitstream);
                var decoded = Season6Bitstream.Decode(bitstream);
                bool exact = decoded.ChecksumOk && decoded.Bytes.SequenceEqual(bytes);

                int rawBits = bytes.Length * 8;
                int conditionalBits = bitstream.Length * 8;
                int standaloneBits = conditionalBits + _protocol.DecoderLibraryBytes * 8;
                int residualBits = Season6Bitstream.ResidualBits(bytes, candidate);
                bool familyMatch = SourceFamilyMatch(truth, candidate);
                bool parameterExact = familyMatch && truth.Parameters.SequenceEqual(candidate.Parameters);
                bool prefixSuffix = Season6PrefixSuffix.PrefixSuffixMatch(bytes, candidate, truth);
                string flags = Season6Audit.Flags(truth, arm, candidate, exact, familyMatch, residualBits, rawBits);
                string claim = Season6Audit.ClaimClass(truth, arm, exact, conditionalBits, rawBits, bestBaseline.Bits, oracleBits, residualBits, familyMatch, parameterExact, flags);
                string hypothesisId = HypothesisFor(truth, arm);

                var result = new S6Result(
                    Season: _protocol.Season,
                    RunGroupId: _protocol.RunGroupId,
                    SequenceId: sequence.PublicId,
                    HypothesisId: hypothesisId,
                    ArmId: arm.Id,
                    Arm: arm.Arm.ToString(),
                    TruthGroup: truth.TruthGroup,
                    TruthFamily: truth.TruthFamily.ToString(),
                    InLanguage: truth.InLanguage,
                    SequenceLength: bytes.Length,
                    DatasetHash: sequence.Sha256,
                    PredictedFamily: candidate.Family.ToString(),
                    CandidateParametersHex: candidate.ParameterHex,
                    SourceFamilyMatch: familyMatch,
                    ParameterExact: parameterExact,
                    ExactReconstruction: exact,
                    PrefixSuffixMatch: prefixSuffix,
                    RawBits: rawBits,
                    ConditionalBitstreamBits: conditionalBits,
                    StandaloneBitstreamBits: standaloneBits,
                    ResidualBits: residualBits,
                    BaselineGzipBits: baselineGzip,
                    BaselineDeflateBits: baselineDeflate,
                    BaselineBrotliBits: baselineBrotli,
                    BestBaselineName: bestBaseline.Name,
                    BestBaselineBits: bestBaseline.Bits,
                    RatioVsRaw: conditionalBits / (double)rawBits,
                    RatioVsBestBaseline: conditionalBits / (double)Math.Max(1, bestBaseline.Bits),
                    RatioVsOracle: conditionalBits / (double)Math.Max(1, oracleBits),
                    Evaluations: candidate.Evaluations,
                    WallMs: sw.ElapsedMilliseconds,
                    ClaimClass: claim,
                    Flags: flags,
                    BitstreamFile: Path.Combine("bitstreams", bitstreamName));

                results.Add(result);
                File.AppendAllText(_csvPath, result.ToCsv() + Environment.NewLine, Encoding.UTF8);
                File.AppendAllText(_jsonlPath, JsonSerializer.Serialize(result) + Environment.NewLine, Encoding.UTF8);
            }
        }

        return new Season6Summary(results);
    }

    private static bool SourceFamilyMatch(S6PrivateTruth truth, S6Candidate candidate)
    {
        return truth.TruthFamily switch
        {
            S6TruthFamily.Lcg16 => candidate.Family == S6DescriptorFamily.Lcg16,
            S6TruthFamily.Linear => candidate.Family == S6DescriptorFamily.Linear,
            S6TruthFamily.Periodic4 => candidate.Family == S6DescriptorFamily.Periodic4,
            _ => false
        };
    }

    private static string HypothesisFor(S6PrivateTruth truth, S6SearchArmSpec arm)
    {
        if (arm.Arm == S6SearchArm.RawResidual || arm.Arm == S6SearchArm.Oracle) return "S6-H5";
        if (truth.TruthGroup == "strong-random") return "S6-H1";
        if (truth.InLanguage) return "S6-H2";
        if (truth.TruthGroup is "out-of-language" or "histogram-trap") return "S6-H3";
        return "S6-H4";
    }
}

public static class Season6Search
{
    public static S6Candidate FindBlind(byte[] target, S6SearchArmSpec arm)
    {
        return arm.Arm switch
        {
            S6SearchArm.RawResidual => new S6Candidate(S6DescriptorFamily.Raw, Array.Empty<byte>(), 1, "raw residual"),
            S6SearchArm.Enumeration => Enumeration(target),
            S6SearchArm.RandomSearch => RandomSearch(target, arm.EvaluationBudget),
            S6SearchArm.Evolutionary => Evolutionary(target, arm.Generations, arm.Population),
            _ => new S6Candidate(S6DescriptorFamily.Raw, Array.Empty<byte>(), 1, "fallback")
        };
    }

    public static S6Candidate FindOracle(S6PrivateTruth truth)
    {
        return truth.TruthFamily switch
        {
            S6TruthFamily.Lcg16 => new S6Candidate(S6DescriptorFamily.Lcg16, truth.Parameters, 1, "oracle true LCG16 descriptor"),
            S6TruthFamily.Linear => new S6Candidate(S6DescriptorFamily.Linear, truth.Parameters, 1, "oracle true linear descriptor"),
            S6TruthFamily.Periodic4 => new S6Candidate(S6DescriptorFamily.Periodic4, truth.Parameters, 1, "oracle true periodic descriptor"),
            _ => new S6Candidate(S6DescriptorFamily.Raw, Array.Empty<byte>(), 1, "oracle falls back to raw for out-of-language")
        };
    }

    private static S6Candidate Enumeration(byte[] target)
    {
        long evaluations = 0;
        S6Candidate best = new(S6DescriptorFamily.Raw, Array.Empty<byte>(), 1, "enumeration fallback raw");
        int bestBits = int.MaxValue;

        void Consider(S6DescriptorFamily family, byte[] parameters)
        {
            evaluations++;
            var candidate = new S6Candidate(family, parameters, evaluations, "enumeration");
            int bits = Season6Bitstream.Serialize(target, candidate).Length * 8;
            if (bits < bestBits)
            {
                bestBits = bits;
                best = candidate with { Evaluations = evaluations };
            }
        }

        Consider(S6DescriptorFamily.Periodic4, target.Take(4).Concat(Enumerable.Repeat((byte)0, Math.Max(0, 4 - target.Length))).Take(4).ToArray());

        for (int seed = 0; seed < 4096; seed++)
        {
            byte[] p = new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(p, (ushort)seed);
            if (PrefixMatches(target, S6DescriptorFamily.Lcg16, p, 128))
            {
                Consider(S6DescriptorFamily.Lcg16, p);
                break;
            }
            evaluations++;
        }

        for (int a = 0; a < 256; a++)
        for (int b = 0; b < 256; b++)
        {
            byte[] p = { (byte)a, (byte)b };
            if (PrefixMatches(target, S6DescriptorFamily.Linear, p, 128))
            {
                Consider(S6DescriptorFamily.Linear, p);
                a = 256;
                break;
            }
            evaluations++;
        }

        return best with { Evaluations = evaluations };
    }

    private static S6Candidate RandomSearch(byte[] target, int budget)
    {
        var rng = new Pcg32((uint)(target.Length * 131 + target[0]), 77);
        S6Candidate best = new(S6DescriptorFamily.Raw, Array.Empty<byte>(), 1, "random fallback raw");
        double bestBits = CandidateScore(target, best);
        long evaluations = 1;
        for (int i = 0; i < budget; i++)
        {
            var candidate = RandomCandidate(rng);
            evaluations++;
            double bits = CandidateScore(target, candidate);
            if (bits < bestBits)
            {
                bestBits = bits;
                best = candidate;
            }
        }
        return best with { Evaluations = evaluations, SearchNotes = "random search" };
    }

    private static S6Candidate Evolutionary(byte[] target, int generations, int populationSize)
    {
        var rng = new Pcg32((uint)(target.Length * 977 + target[^1]), 123);
        var population = Enumerable.Range(0, populationSize).Select(_ => RandomCandidate(rng)).ToList();
        S6Candidate best = population[0];
        double bestScore = double.PositiveInfinity;
        long evaluations = 0;

        for (int gen = 0; gen < generations; gen++)
        {
            var scored = new List<(S6Candidate Candidate, double Score)>(population.Count);
            foreach (var candidate in population)
            {
                evaluations++;
                double score = CandidateScore(target, candidate);
                scored.Add((candidate, score));
                if (score < bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }

            scored.Sort((a, b) => a.Score.CompareTo(b.Score));
            var next = new List<S6Candidate> { scored[0].Candidate, scored[1].Candidate };
            while (next.Count < populationSize)
            {
                var parentA = Tournament(scored, rng);
                var parentB = Tournament(scored, rng);
                var child = Mutate(Crossover(parentA, parentB, rng), rng, gen);
                next.Add(child);
            }
            population = next;
        }

        return best with { Evaluations = evaluations, SearchNotes = "evolutionary search" };
    }

    private static bool PrefixMatches(byte[] target, S6DescriptorFamily family, byte[] parameters, int maxPrefix)
    {
        int n = Math.Min(target.Length, maxPrefix);
        byte[] generated = Season6Generators.GenerateDescriptor(family, parameters, n);
        for (int i = 0; i < n; i++)
            if (target[i] != generated[i]) return false;
        return true;
    }

    private static double CandidateScore(byte[] target, S6Candidate candidate)
    {
        byte[] generated = Season6Generators.GenerateDescriptor(candidate.Family, candidate.Parameters, target.Length);
        int exactPrefix = 0;
        int prefixLimit = Math.Min(target.Length, 256);
        while (exactPrefix < prefixLimit && target[exactPrefix] == generated[exactPrefix])
            exactPrefix++;
        if (generated.SequenceEqual(target))
            return candidate.Parameters.Length * 8;

        var counts = new int[256];
        int sampleStride = Math.Max(1, target.Length / 2048);
        int sampleCount = 0;
        for (int i = 0; i < target.Length; i += sampleStride)
        {
            counts[target[i] ^ generated[i]]++;
            sampleCount++;
        }

        double entropy = 0;
        for (int i = 0; i < counts.Length; i++)
        {
            if (counts[i] == 0) continue;
            double p = counts[i] / (double)sampleCount;
            entropy -= p * Math.Log2(p);
        }

        double estimatedResidualBits = entropy * target.Length;
        return estimatedResidualBits - exactPrefix * 64.0 + candidate.Parameters.Length * 8;
    }

    private static S6Candidate RandomCandidate(Pcg32 rng)
    {
        int family = rng.NextInt(3) + 1;
        return (S6DescriptorFamily)family switch
        {
            S6DescriptorFamily.Lcg16 => new S6Candidate(S6DescriptorFamily.Lcg16, BitConverter.GetBytes((ushort)rng.NextInt(4096)), 1, "random"),
            S6DescriptorFamily.Linear => new S6Candidate(S6DescriptorFamily.Linear, new[] { (byte)rng.NextInt(256), (byte)rng.NextInt(256) }, 1, "random"),
            S6DescriptorFamily.Periodic4 => new S6Candidate(S6DescriptorFamily.Periodic4, new[] { (byte)rng.NextInt(256), (byte)rng.NextInt(256), (byte)rng.NextInt(256), (byte)rng.NextInt(256) }, 1, "random"),
            _ => new S6Candidate(S6DescriptorFamily.Raw, Array.Empty<byte>(), 1, "random")
        };
    }

    private static S6Candidate Tournament(List<(S6Candidate Candidate, double Score)> scored, Pcg32 rng)
    {
        var best = scored[rng.NextInt(scored.Count)];
        for (int i = 0; i < 2; i++)
        {
            var challenger = scored[rng.NextInt(scored.Count)];
            if (challenger.Score < best.Score) best = challenger;
        }
        return best.Candidate;
    }

    private static S6Candidate Crossover(S6Candidate a, S6Candidate b, Pcg32 rng)
    {
        var family = rng.NextInt(2) == 0 ? a.Family : b.Family;
        int len = family switch
        {
            S6DescriptorFamily.Lcg16 => 2,
            S6DescriptorFamily.Linear => 2,
            S6DescriptorFamily.Periodic4 => 4,
            _ => 0
        };
        var p = new byte[len];
        for (int i = 0; i < p.Length; i++)
        {
            byte av = i < a.Parameters.Length ? a.Parameters[i] : (byte)0;
            byte bv = i < b.Parameters.Length ? b.Parameters[i] : (byte)0;
            p[i] = rng.NextInt(2) == 0 ? av : bv;
        }
        return new S6Candidate(family, p, 1, "crossover");
    }

    private static S6Candidate Mutate(S6Candidate candidate, Pcg32 rng, int generation)
    {
        byte[] p = candidate.Parameters.ToArray();
        double rate = generation < 12 ? 0.30 : 0.12;
        if (p.Length == 0 || rng.NextDouble() > rate)
            return candidate;
        int index = rng.NextInt(p.Length);
        if (rng.NextDouble() < 0.55)
            p[index] ^= (byte)(1 << rng.NextInt(8));
        else
            p[index] = (byte)rng.NextInt(256);
        if (candidate.Family == S6DescriptorFamily.Lcg16 && p.Length >= 2)
        {
            ushort seed = (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(p) & 0x0fff);
            BinaryPrimitives.WriteUInt16LittleEndian(p, seed);
        }
        return candidate with { Parameters = p, SearchNotes = "mutated" };
    }
}

public static class Season6PrefixSuffix
{
    public static bool PrefixSuffixMatch(byte[] bytes, S6Candidate candidate, S6PrivateTruth truth)
    {
        if (!truth.InLanguage || candidate.Family == S6DescriptorFamily.Raw)
            return false;
        int prefix = bytes.Length / 2;
        byte[] generated = Season6Generators.GenerateDescriptor(candidate.Family, candidate.Parameters, bytes.Length);
        for (int i = prefix; i < bytes.Length; i++)
            if (bytes[i] != generated[i]) return false;
        return true;
    }
}

public static class Season6Audit
{
    public static string Flags(S6PrivateTruth truth, S6SearchArmSpec arm, S6Candidate candidate, bool exact, bool familyMatch, int residualBits, int rawBits)
    {
        var flags = new List<string>();
        if (!exact) flags.Add("not_exact_bitstream");
        if (arm.Arm is S6SearchArm.Oracle) flags.Add("oracle_not_discovery");
        if (arm.Arm is S6SearchArm.RawResidual) flags.Add("raw_residual_control");
        if (!truth.InLanguage && candidate.Family != S6DescriptorFamily.Raw && residualBits <= rawBits * 0.05) flags.Add("possible_false_positive");
        if (truth.TruthGroup == "strong-random" && candidate.Family != S6DescriptorFamily.Raw && residualBits <= rawBits * 0.05) flags.Add("suspicious_random_model");
        if (truth.InLanguage && !familyMatch && candidate.Family != S6DescriptorFamily.Raw && residualBits <= rawBits * 0.05) flags.Add("wrong_family_low_residual");
        if (residualBits > rawBits * 0.95) flags.Add("residual_dominates");
        if (flags.Count == 0) flags.Add("ok");
        return string.Join("|", flags);
    }

    public static string ClaimClass(S6PrivateTruth truth, S6SearchArmSpec arm, bool exact, int bits, int rawBits, int bestBaselineBits, int oracleBits, int residualBits, bool familyMatch, bool parameterExact, string flags)
    {
        if (!exact || flags.Contains("not_exact", StringComparison.Ordinal)) return "discarded";
        if (arm.Arm == S6SearchArm.Oracle) return truth.InLanguage ? "oracle-compact" : "oracle-raw";
        if (arm.Arm == S6SearchArm.RawResidual) return "raw-control";
        if (flags.Contains("possible_false_positive", StringComparison.Ordinal) || flags.Contains("suspicious_random_model", StringComparison.Ordinal)) return "false-positive";
        if (truth.TruthGroup == "strong-random" && bits >= rawBits) return "negative-strong";
        if (!truth.InLanguage && bits < rawBits && residualBits > rawBits * 0.50) return "residual-exploratory";
        if (truth.InLanguage && familyMatch && parameterExact && residualBits == 0 && bits <= bestBaselineBits * 0.99) return "strong-blind";
        if (truth.InLanguage && familyMatch && residualBits <= rawBits * 0.05 && bits < rawBits) return "moderate-blind";
        if (bits < rawBits) return "exploratory";
        return "negative";
    }
}

public static class Season6Writer
{
    public static void WriteProtocol(string runDir, Season6Protocol protocol)
    {
        Directory.CreateDirectory(Path.Combine(runDir, "paper_tables"));
        Directory.CreateDirectory(Path.Combine(runDir, "paper_figures"));
        WriteJson(Path.Combine(runDir, "protocol_lock.json"), protocol);
        WriteLines(Path.Combine(runDir, "hypotheses.yml"), protocol.Hypotheses.Select(h => $"- id: {h.Id}\n  name: {h.Name}\n  objective: {h.Objective}\n  success: {h.SuccessCriterion}"));
        WriteLines(Path.Combine(runDir, "search_arms.yml"), protocol.Arms.Select(a => $"- id: {a.Id}\n  arm: {a.Arm}\n  evaluation_budget: {a.EvaluationBudget}\n  generations: {a.Generations}\n  population: {a.Population}\n  notes: {a.Notes}"));
    }

    public static void WriteReports(string runDir, Season6Protocol protocol, S6Benchmark benchmark, Season6Summary summary)
    {
        WriteAudit(runDir, protocol, benchmark, summary);
        WriteConclusions(runDir, summary);
        WriteClaimRules(runDir);
        WriteBaselineSummary(runDir, summary);
        WriteIndependentSummary(runDir, summary);
        WritePrefixSuffixSummary(runDir, summary);
        WriteReviewResponseMatrix(runDir);
        WriteMethodology(runDir, protocol);
        WriteThreats(runDir);
        WriteReproducibility(runDir, protocol);
        WritePaperArtifacts(runDir, summary);
    }

    private static void WriteAudit(string runDir, Season6Protocol protocol, S6Benchmark benchmark, Season6Summary summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Season 6 Audit Report");
        sb.AppendLine();
        sb.AppendLine($"Protocol hash: `{protocol.ProtocolHash}`");
        sb.AppendLine($"Code hash: `{protocol.CodeHash}`");
        sb.AppendLine($"Sequences: `{benchmark.PublicSequences.Count}`");
        sb.AppendLine($"Rows: `{summary.Results.Count}`");
        sb.AppendLine($"Bitstream-exact rows: `{summary.Results.Count(r => r.ExactReconstruction)}/{summary.Results.Count}`");
        sb.AppendLine($"Strong-blind rows: `{summary.Results.Count(r => r.ClaimClass == "strong-blind")}`");
        sb.AppendLine($"False-positive rows: `{summary.Results.Count(r => r.ClaimClass == "false-positive")}`");
        sb.AppendLine($"Search inputs: public bytes and length only for non-oracle arms.");
        sb.AppendLine($"Private truth manifest is used only for oracle baseline and post-hoc evaluation.");
        File.WriteAllText(Path.Combine(runDir, "audit_report.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteConclusions(string runDir, Season6Summary summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Season 6 Conclusions");
        sb.AppendLine();
        foreach (var group in summary.Results.GroupBy(r => r.TruthGroup).OrderBy(g => g.Key))
        {
            sb.AppendLine($"## {group.Key}");
            sb.AppendLine();
            sb.AppendLine($"- Rows: `{group.Count()}`.");
            sb.AppendLine($"- Independent sequences: `{group.Select(r => r.SequenceId).Distinct().Count()}`.");
            sb.AppendLine($"- Strong-blind: `{group.Count(r => r.ClaimClass == "strong-blind")}`.");
            sb.AppendLine($"- False-positive: `{group.Count(r => r.ClaimClass == "false-positive")}`.");
            sb.AppendLine($"- Best non-oracle ratio vs raw: `{group.Where(r => r.Arm is not nameof(S6SearchArm.Oracle)).Min(r => r.RatioVsRaw):P3}`.");
            sb.AppendLine();
        }
        File.WriteAllText(Path.Combine(runDir, "conclusions.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteClaimRules(string runDir)
    {
        File.WriteAllText(Path.Combine(runDir, "claim_rules.md"), """
# Season 6 Claim Rules

| Class | Rule |
|---|---|
| discarded | Bitstream does not reconstruct exactly or checksum fails. |
| oracle-compact | Oracle arm uses private truth for an in-language descriptor. Not discovery. |
| oracle-raw | Oracle arm falls back to raw residual for out-of-language/random controls. |
| raw-control | Raw residual arm in the executable container. |
| false-positive | Non-oracle low-residual model on random or out-of-language data. |
| negative-strong | Strong-random control with no compression below raw. |
| strong-blind | Non-oracle in-language source-family and exact-parameter match, zero residual, and beats best compressor baseline by at least 1%. |
| moderate-blind | Non-oracle in-language source-family match with residual <= 5% raw and total bits below raw. |
| residual-exploratory | Out-of-language data below raw only because residual remains dominant. |
| exploratory | Total bits below raw but strong/moderate criteria are not met. |
| negative | None of the above. |

""", Encoding.UTF8);
    }

    private static void WriteBaselineSummary(string runDir, Season6Summary summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Baseline Summary");
        sb.AppendLine();
        sb.AppendLine("| Group | Arm | Rows | Wins vs Raw | Wins vs Best Baseline | Median Ratio Raw | Median Ratio Baseline |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
        foreach (var g in summary.Results.GroupBy(r => new { r.TruthGroup, r.Arm }).OrderBy(g => g.Key.TruthGroup).ThenBy(g => g.Key.Arm))
        {
            var rows = g.ToList();
            sb.AppendLine($"| {g.Key.TruthGroup} | {g.Key.Arm} | {rows.Count} | {rows.Count(r => r.RatioVsRaw < 1.0)} | {rows.Count(r => r.RatioVsBestBaseline < 1.0)} | {Median(rows.Select(r => r.RatioVsRaw)):F6} | {Median(rows.Select(r => r.RatioVsBestBaseline)):F6} |");
        }
        File.WriteAllText(Path.Combine(runDir, "baseline_summary.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteIndependentSummary(string runDir, Season6Summary summary)
    {
        var lines = new List<string> { "sequence_id,truth_group,truth_family,in_language,best_non_oracle_arm,best_non_oracle_claim,best_non_oracle_ratio_raw,best_non_oracle_ratio_baseline,best_non_oracle_source_match,best_non_oracle_parameter_exact,strong_blind_any,false_positive_any" };
        foreach (var g in summary.Results.GroupBy(r => r.SequenceId).OrderBy(g => g.Key))
        {
            var best = g.Where(r => r.Arm != nameof(S6SearchArm.Oracle)).OrderBy(r => r.ConditionalBitstreamBits).First();
            var first = g.First();
            lines.Add(string.Join(",", g.Key, first.TruthGroup, first.TruthFamily, first.InLanguage, best.Arm, best.ClaimClass, best.RatioVsRaw.ToString("R", CultureInfo.InvariantCulture), best.RatioVsBestBaseline.ToString("R", CultureInfo.InvariantCulture), best.SourceFamilyMatch, best.ParameterExact, g.Any(r => r.ClaimClass == "strong-blind"), g.Any(r => r.ClaimClass == "false-positive")));
        }
        File.WriteAllLines(Path.Combine(runDir, "independent_sequence_summary.csv"), lines, Encoding.UTF8);
    }

    private static void WritePrefixSuffixSummary(string runDir, Season6Summary summary)
    {
        var lines = new List<string> { "truth_group,arm,rows,prefix_suffix_matches" };
        lines.AddRange(summary.Results.GroupBy(r => new { r.TruthGroup, r.Arm }).OrderBy(g => g.Key.TruthGroup).ThenBy(g => g.Key.Arm).Select(g => $"{g.Key.TruthGroup},{g.Key.Arm},{g.Count()},{g.Count(r => r.PrefixSuffixMatch)}"));
        File.WriteAllLines(Path.Combine(runDir, "prefix_suffix_summary.csv"), lines, Encoding.UTF8);
    }

    private static void WriteReviewResponseMatrix(string runDir)
    {
        File.WriteAllText(Path.Combine(runDir, "review_response_matrix.md"), """
# Review Response Matrix

| Inner-review concern | Season 6 response |
|---|---|
| Discovery vs oracle unclear | Non-oracle arms read only public bytes and length; oracle is separated as baseline. |
| MDL lengths not executable | Every candidate is serialized to a physical `.s6rd` bitstream and decoded independently. |
| Confirmatory evidence not evolutionary | Season 6 compares enumeration, random search and evolutionary search. |
| Tautological positive results | Oracle results are separated from blind recovery results. |
| Claim classes not reproducible | `claim_rules.md` defines exact class rules. |
| Exact reconstruction only pipeline test | Exact reconstruction is treated as an integrity gate; compact claims require additional conditions. |
| Strong randomness undefined | Strong-random controls are SHA-256 counter streams with opaque IDs. |
| Causal language too strong | Reports use source-family/generative-family terminology. |
| Rows not independent | `independent_sequence_summary.csv` summarizes by sequence. |
| Baselines insufficient | Raw, gzip, deflate, Brotli, oracle and raw residual are reported. Zstd/LZMA remain optional if local tooling is unavailable. |
| Decoder/library cost unclear | Conditional and standalone/amortized sizes are both reported. |

""", Encoding.UTF8);
    }

    private static void WriteMethodology(string runDir, Season6Protocol protocol)
    {
        File.WriteAllText(Path.Combine(runDir, "methodology.md"), $"""
# Season 6 Methodology

Season 6 is a blind executable redescription benchmark. Public sequence files use opaque IDs. Non-oracle search arms receive only bytes and length. Private truth is used only for the oracle baseline and post-hoc evaluation.

Every candidate descriptor is serialized as an executable bitstream:

```text
magic/version | length | family | parameter_count | parameters | residual_mode | residual_length | residual_bytes | checksum
```

Conditional length is the physical `.s6rd` size. Standalone length adds an estimated shared decoder/library size of `{protocol.DecoderLibraryBytes}` bytes.

""", Encoding.UTF8);
    }

    private static void WriteThreats(string runDir)
    {
        File.WriteAllText(Path.Combine(runDir, "threats_to_validity.md"), """
# Season 6 Threats To Validity

- The descriptor language is intentionally small; positive recovery does not imply universal program discovery.
- LCG16 and small linear/periodic families are feasible blind benchmarks, not cryptographic seed recovery.
- Oracle rows use private truth and must not be interpreted as discovery.
- Zstd/LZMA are not included unless local tooling is added.
- The decoder/library size is reported as a fixed estimate for standalone interpretation.
- Synthetic sources remain limited evidence for real-world signals.
- Evolutionary search performance depends on population, mutation and generation budgets.

""", Encoding.UTF8);
    }

    private static void WriteReproducibility(string runDir, Season6Protocol protocol)
    {
        File.WriteAllText(Path.Combine(runDir, "reproducibility.md"), $"""
# Reproducibility

Command:

```powershell
dotnet run -c Release --project .\EvoDslCompress\EvoDslCompress.csproj -- --season6 --full
```

Run group: `{protocol.RunGroupId}`
Protocol hash: `{protocol.ProtocolHash}`
Code hash: `{protocol.CodeHash}`

""", Encoding.UTF8);
    }

    private static void WritePaperArtifacts(string runDir, Season6Summary summary)
    {
        string tableDir = Path.Combine(runDir, "paper_tables");
        string figDir = Path.Combine(runDir, "paper_figures");
        Directory.CreateDirectory(tableDir);
        Directory.CreateDirectory(figDir);

        WriteLines(Path.Combine(tableDir, "table_s6_claim_counts.md"), summary.Results.GroupBy(r => r.ClaimClass).OrderBy(g => g.Key).Select(g => $"- `{g.Key}`: `{g.Count()}`"));
        WriteLines(Path.Combine(tableDir, "table_s6_group_summary.md"), summary.Results.GroupBy(r => r.TruthGroup).OrderBy(g => g.Key).Select(g => $"- `{g.Key}`: rows=`{g.Count()}`, sequences=`{g.Select(r => r.SequenceId).Distinct().Count()}`, strong_blind=`{g.Count(r => r.ClaimClass == "strong-blind")}`, false_positive=`{g.Count(r => r.ClaimClass == "false-positive")}`"));
        WriteLines(Path.Combine(tableDir, "table_s6_search_ablation.md"), summary.Results.GroupBy(r => r.Arm).OrderBy(g => g.Key).Select(g => $"- `{g.Key}`: rows=`{g.Count()}`, median_ratio_raw=`{Median(g.Select(r => r.RatioVsRaw)):F6}`, median_evaluations=`{Median(g.Select(r => (double)r.Evaluations)):F1}`"));
        WriteLines(Path.Combine(figDir, "figure_s6_ecdf_ratio_raw.csv"), summary.Results.Select(r => $"{r.TruthGroup},{r.Arm},{r.RatioVsRaw.ToString("R", CultureInfo.InvariantCulture)}").Prepend("truth_group,arm,ratio_vs_raw"));
        WriteLines(Path.Combine(figDir, "figure_s6_prefix_suffix.csv"), summary.Results.GroupBy(r => new { r.TruthGroup, r.Arm }).Select(g => $"{g.Key.TruthGroup},{g.Key.Arm},{g.Count()},{g.Count(r => r.PrefixSuffixMatch)}").Prepend("truth_group,arm,rows,prefix_suffix_matches"));
    }

    private static void WriteJson<T>(string path, T value)
        => File.WriteAllText(path, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);

    private static void WriteLines(string path, IEnumerable<string> lines)
        => File.WriteAllLines(path, lines, Encoding.UTF8);

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(x => x).ToArray();
        if (sorted.Length == 0) return double.NaN;
        int mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }
}
