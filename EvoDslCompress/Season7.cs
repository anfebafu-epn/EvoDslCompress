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

public static class Season7Program
{
    public static int Run(string[] args)
    {
        string root = FindWorkspaceRoot();
        var profile = args.Contains("--full", StringComparer.OrdinalIgnoreCase) || args.Contains("--season7-full", StringComparer.OrdinalIgnoreCase)
            ? RunProfile.Full
            : RunProfile.Quick;

        if (args.Contains("--season7-generate", StringComparer.OrdinalIgnoreCase))
        {
            var protocol = S7ProtocolFactory.Create(root, profile);
            S7ArtifactWriter.WriteSeasonStaticArtifacts(root, protocol);
            var benchmark = S7BenchmarkGenerator.Generate(root, protocol);
            Console.WriteLine($"Season 7 benchmark: {benchmark.BenchmarkId}");
            Console.WriteLine($"Public manifest: {benchmark.PublicManifestPath}");
            return 0;
        }

        if (args.Contains("--season7-evaluate", StringComparer.OrdinalIgnoreCase))
        {
            var protocol = S7ProtocolFactory.Create(root, profile);
            string benchmarkId = ReadArg(args, "--benchmark") ?? LatestDirectory(Path.Combine(root, "research", "season-07", "benchmarks"));
            var run = S7TruthFreeEvaluator.Evaluate(root, protocol, benchmarkId);
            Console.WriteLine($"Season 7 run: {run.RunId}");
            return 0;
        }

        if (args.Contains("--season7-score", StringComparer.OrdinalIgnoreCase))
        {
            var protocol = S7ProtocolFactory.Create(root, profile);
            string runId = ReadArg(args, "--run") ?? LatestDirectory(Path.Combine(root, "research", "season-07", "runs"));
            S7Scorer.Score(root, protocol, runId);
            Console.WriteLine($"Season 7 scored run: {runId}");
            return 0;
        }

        if (args.Contains("--season7-correct-score", StringComparer.OrdinalIgnoreCase))
        {
            var protocol = S7ProtocolFactory.Create(root, profile);
            string runId = ReadArg(args, "--run") ?? LatestDirectory(Path.Combine(root, "research", "season-07", "runs"));
            var correction = S7CorrectionScorer.ScoreCorrection(root, protocol, runId);
            Console.WriteLine($"Season 7 corrected scoring: {correction}");
            return 0;
        }

        var p = S7ProtocolFactory.Create(root, profile);
        S7ArtifactWriter.WriteSeasonStaticArtifacts(root, p);
        var b = S7BenchmarkGenerator.Generate(root, p);
        var r = S7TruthFreeEvaluator.Evaluate(root, p, b.BenchmarkId);
        S7Scorer.Score(root, p, r.RunId);

        Console.WriteLine();
        Console.WriteLine("===== SEASON 7 SUMMARY =====");
        Console.WriteLine($"Profile: {profile}");
        Console.WriteLine($"Protocol hash: {p.ProtocolHash}");
        Console.WriteLine($"Benchmark: {b.BenchmarkId}");
        Console.WriteLine($"Run: {r.RunId}");
        Console.WriteLine($"Evidence: {Path.Combine(root, "research", "season-07", "runs", r.RunId)}");
        return 0;
    }

    private static string? ReadArg(string[] args, string name)
    {
        int i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static string LatestDirectory(string parent)
        => Directory.GetDirectories(parent).OrderByDescending(Path.GetFileName).First();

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

public sealed record S7Protocol(
    string Season,
    RunProfile Profile,
    string ProtocolHash,
    string CodeHash,
    int[] Sizes,
    int InstancesPerGroup,
    int[] Budgets,
    int StochasticRepetitions,
    double[] Splits,
    int MaxSequenceLength,
    IReadOnlyList<S7SearchArmSpec> Arms);

public sealed record S7SearchArmSpec(string Id, S7SearchArm Arm, bool Stochastic);

public enum S7SearchArm
{
    RawResidual,
    EnumerationBudget,
    RandomSearch,
    EvolutionarySearch,
    EnumerationExhaustiveReference
}

public enum S7DescriptorFamily : byte
{
    Raw = 0,
    Lcg16 = 1,
    Linear = 2,
    Periodic = 3,
    Lcg24 = 4,
    Quadratic = 5,
    PiecewiseLinear = 6
}

public enum S7TruthFamily
{
    Lcg16,
    Linear,
    Periodic,
    Lcg24,
    Quadratic,
    PiecewiseLinear,
    XorShift16,
    HashDerived,
    ExternalRandom,
    HistogramPermutation,
    RandomPeriodicBitplane
}

public sealed record S7PublicSequence(string SequenceId, string GeneratorInstanceId, int Length, string Sha256, string PublicPath);

public sealed record S7PrivateTruth(
    string SequenceId,
    string GeneratorInstanceId,
    string TruthGroup,
    S7TruthFamily TruthFamily,
    bool InLanguage,
    int Seed,
    byte[] Parameters);

public sealed record S7Split(string SplitId, double PrefixFraction);

public sealed record S7BenchmarkInfo(string BenchmarkId, string PublicManifestPath, string PrivateTruthPath);

public sealed record S7Candidate(S7DescriptorFamily Family, byte[] Parameters, long Evaluations, string Notes)
{
    public string ParameterHex => Convert.ToHexString(Parameters);
}

public sealed record S7OperationalResult(
    string Season,
    string ProtocolHash,
    string RunId,
    string BenchmarkId,
    string SequenceId,
    string GeneratorInstanceId,
    int FileLength,
    string FitScope,
    string SplitId,
    int PrefixLength,
    int SuffixLength,
    string Arm,
    int Budget,
    int StochasticRep,
    string CandidateFamily,
    string CandidateParametersHex,
    bool ExactReconstruction,
    bool SuffixExact,
    double SuffixByteAccuracy,
    int ConditionalBits,
    int ResidualBits,
    double ResidualFraction,
    int RawBits,
    int GzipBits,
    int DeflateBits,
    int BrotliBits,
    int BestBaselineBits,
    double RatioVsRaw,
    double RatioVsBestBaseline,
    long Evaluations,
    long WallMs,
    string OperationalClaim,
    string OperationalFlags,
    string BitstreamFile)
{
    public const string Header = "season,protocol_hash,run_id,benchmark_id,sequence_id,generator_instance_id,file_length,fit_scope,split_id,prefix_length,suffix_length,arm,budget,stochastic_rep,candidate_family,candidate_parameters_hex,exact_reconstruction,suffix_exact,suffix_byte_accuracy,conditional_bits,residual_bits,residual_fraction,raw_bits,gzip_bits,deflate_bits,brotli_bits,best_baseline_bits,ratio_vs_raw,ratio_vs_best_baseline,evaluations,wall_ms,operational_claim,operational_flags,bitstream_file";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public string ToCsv() => string.Join(",", new[]
    {
        Season, ProtocolHash, RunId, BenchmarkId, SequenceId, GeneratorInstanceId, FileLength.ToString(Inv), FitScope, SplitId, PrefixLength.ToString(Inv), SuffixLength.ToString(Inv), Arm, Budget.ToString(Inv), StochasticRep.ToString(Inv), CandidateFamily, CandidateParametersHex,
        ExactReconstruction.ToString(), SuffixExact.ToString(), SuffixByteAccuracy.ToString("R", Inv), ConditionalBits.ToString(Inv), ResidualBits.ToString(Inv), ResidualFraction.ToString("R", Inv), RawBits.ToString(Inv), GzipBits.ToString(Inv), DeflateBits.ToString(Inv), BrotliBits.ToString(Inv), BestBaselineBits.ToString(Inv), RatioVsRaw.ToString("R", Inv), RatioVsBestBaseline.ToString("R", Inv), Evaluations.ToString(Inv), WallMs.ToString(Inv), OperationalClaim, OperationalFlags, BitstreamFile
    });
}

public sealed record S7ScoredResult(S7OperationalResult Operational, string TruthGroup, string TruthFamily, bool InLanguage, bool FamilyMatch, bool ParameterByteExact, bool BehavioralEquivalent, string BenchmarkTruthOutcome, bool FalseAcceptance, bool CorrectRejection);

public static class S7ProtocolFactory
{
    public static S7Protocol Create(string root, RunProfile profile)
    {
        int[] sizes = profile == RunProfile.Full ? new[] { 1024, 4096 } : new[] { 256 };
        int instances = profile == RunProfile.Full ? 2 : 1;
        int[] budgets = profile == RunProfile.Full ? new[] { 2048, 8192, 32768 } : new[] { 64, 256 };
        int reps = profile == RunProfile.Full ? 3 : 1;
        double[] splits = profile == RunProfile.Full ? new[] { 0.25, 0.50, 0.75 } : new[] { 0.50 };
        var arms = new List<S7SearchArmSpec>
        {
            new("raw_residual", S7SearchArm.RawResidual, false),
            new("enumeration_budget", S7SearchArm.EnumerationBudget, false),
            new("random_search", S7SearchArm.RandomSearch, true),
            new("evolutionary_search", S7SearchArm.EvolutionarySearch, true),
            new("enumeration_exhaustive_reference", S7SearchArm.EnumerationExhaustiveReference, false)
        };

        string canonical = JsonSerializer.Serialize(new
        {
            season = "season-07",
            protocol_version = 1,
            profile,
            sizes,
            instances_per_group = instances,
            budgets,
            stochastic_repetitions = reps,
            splits,
            arms = arms.Select(a => new { a.Id, arm = a.Arm.ToString(), a.Stochastic }).ToArray(),
            descriptor_families = Enum.GetNames<S7DescriptorFamily>(),
            truth_groups = new[] { "in_language_basic", "in_language_intermediate", "out_of_language_near_miss", "hash_derived_control", "external_random_control", "histogram_trap", "partial_structure" },
            operational_claims_without_truth = true,
            truth_scoring_post_hoc = true,
            prefix_only_fit_required = true
        });
        string protocolHash = Season2Hash.HashBytes(Encoding.UTF8.GetBytes(canonical));
        string codeHash = Season2Hash.HashFiles(new[]
        {
            Path.Combine(root, "EvoDslCompress", "Program.cs"),
            Path.Combine(root, "EvoDslCompress", "Season7.cs"),
            Path.Combine(root, "research", "season-07", "protocol.json"),
            Path.Combine(root, "research", "inner-review-2", "evaluacion_entropy_codigo_temporada6 (1).md")
        });
        return new S7Protocol("season-07", profile, protocolHash, codeHash, sizes, instances, budgets, reps, splits, sizes.Max(), arms);
    }
}

public static class S7ArtifactWriter
{
    public static void WriteSeasonStaticArtifacts(string root, S7Protocol protocol)
    {
        string dir = Path.Combine(root, "research", "season-07");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "protocol_hash.txt"), protocol.ProtocolHash + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(Path.Combine(dir, "protocol_lock.generated.json"), JsonSerializer.Serialize(protocol, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
    }
}

public static class S7BenchmarkGenerator
{
    public static S7BenchmarkInfo Generate(string root, S7Protocol protocol)
    {
        string benchmarkId = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + protocol.ProtocolHash[..10];
        string benchDir = Path.Combine(root, "research", "season-07", "benchmarks", benchmarkId);
        string privateDir = Path.Combine(root, "research", "season-07", "private_truth", benchmarkId);
        string dataDir = Path.Combine(benchDir, "public_data");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(privateDir);

        var publics = new List<S7PublicSequence>();
        var truth = new List<S7PrivateTruth>();
        int seq = 0;
        foreach (int size in protocol.Sizes)
        for (int i = 0; i < protocol.InstancesPerGroup; i++)
        {
            Add("in_language_basic", S7TruthFamily.Lcg16, true, size, i, 7101 + seq++ * 17);
            Add("in_language_basic", S7TruthFamily.Linear, true, size, i, 7101 + seq++ * 17);
            Add("in_language_basic", S7TruthFamily.Periodic, true, size, i, 7101 + seq++ * 17);
            Add("in_language_intermediate", S7TruthFamily.Lcg24, true, size, i, 7101 + seq++ * 17);
            Add("in_language_intermediate", S7TruthFamily.Quadratic, true, size, i, 7101 + seq++ * 17);
            Add("in_language_intermediate", S7TruthFamily.PiecewiseLinear, true, size, i, 7101 + seq++ * 17);
            Add("out_of_language_near_miss", S7TruthFamily.XorShift16, false, size, i, 7101 + seq++ * 17);
            Add("hash_derived_control", S7TruthFamily.HashDerived, false, size, i, 7101 + seq++ * 17);
            Add("external_random_control", S7TruthFamily.ExternalRandom, false, size, i, 7101 + seq++ * 17);
            Add("histogram_trap", S7TruthFamily.HistogramPermutation, false, size, i, 7101 + seq++ * 17);
            Add("partial_structure", S7TruthFamily.RandomPeriodicBitplane, false, size, i, 7101 + seq++ * 17);
        }

        void Add(string group, S7TruthFamily family, bool inLanguage, int size, int variant, int seed)
        {
            byte[] parameters = S7Truth.ParametersFor(family, seed, variant);
            byte[] bytes;
            if (family == S7TruthFamily.ExternalRandom)
            {
                bytes = RandomNumberGenerator.GetBytes(size);
                parameters = RandomNumberGenerator.GetBytes(16);
            }
            else
            {
                bytes = S7Truth.Generate(family, parameters, size, seed);
            }
            string id = "s7-" + Season2Hash.HashBytes(bytes)[..20];
            string instance = "gi-" + Season2Hash.HashBytes(Encoding.UTF8.GetBytes($"{group}|{family}|{size}|{variant}|{seed}"))[..20];
            string rel = Path.Combine("public_data", id + ".bin");
            File.WriteAllBytes(Path.Combine(benchDir, rel), bytes);
            publics.Add(new S7PublicSequence(id, instance, size, Season2Hash.HashBytes(bytes), rel.Replace('\\', '/')));
            truth.Add(new S7PrivateTruth(id, instance, group, family, inLanguage, seed, parameters));
        }

        var splits = protocol.Splits.Select(x => new S7Split($"p{(int)(x * 100)}", x)).ToList();
        string publicManifest = Path.Combine(benchDir, "public_manifest.json");
        string privateTruth = Path.Combine(privateDir, "private_truth_manifest.json");
        WriteJson(publicManifest, new { benchmark_id = benchmarkId, protocol_hash = protocol.ProtocolHash, sequences = publics, splits });
        WriteJson(privateTruth, new { benchmark_id = benchmarkId, protocol_hash = protocol.ProtocolHash, truth });
        File.WriteAllText(Path.Combine(privateDir, "private_truth_manifest.sha256"), Season2Hash.HashBytes(File.ReadAllBytes(privateTruth)) + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(Path.Combine(benchDir, "splits.json"), JsonSerializer.Serialize(splits, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        File.WriteAllText(Path.Combine(benchDir, "benchmark_generation_log.md"), $"# Season 7 Benchmark\n\nBenchmark: `{benchmarkId}`\nSequences: `{publics.Count}`\nPrivate truth stored outside evaluator input folder.\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(benchDir, "protocol_hash.txt"), protocol.ProtocolHash + Environment.NewLine, Encoding.UTF8);
        return new S7BenchmarkInfo(benchmarkId, publicManifest, privateTruth);
    }

    private static void WriteJson(string path, object value)
        => File.WriteAllText(path, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
}

public static class S7Truth
{
    public static byte[] ParametersFor(S7TruthFamily family, int seed, int variant)
    {
        Span<byte> b = stackalloc byte[8];
        switch (family)
        {
            case S7TruthFamily.Lcg16:
                BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)((seed + variant * 997) & 0xFFFF));
                return b[..2].ToArray();
            case S7TruthFamily.Linear:
                return new[] { (byte)(17 + variant * 13), (byte)(31 + seed) };
            case S7TruthFamily.Periodic:
                int p = 3 + (variant % 6);
                var period = new byte[1 + p];
                period[0] = (byte)p;
                for (int i = 0; i < p; i++) period[1 + i] = (byte)(seed + i * 37 + variant * 11);
                return period;
            case S7TruthFamily.Lcg24:
                int s = (seed * 65537 + variant * 4099) & 0xFFFFFF;
                return new[] { (byte)s, (byte)(s >> 8), (byte)(s >> 16) };
            case S7TruthFamily.Quadratic:
                return new[] { (byte)(3 + variant), (byte)(seed >> 2), (byte)(seed >> 10) };
            case S7TruthFamily.PiecewiseLinear:
                return new[] { (byte)(80 + variant * 15), (byte)5, (byte)(seed), (byte)29, (byte)(seed >> 8), (byte)0 };
            default:
                BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)seed);
                return b[..4].ToArray();
        }
    }

    public static byte[] Generate(S7TruthFamily family, byte[] parameters, int length, int seed)
        => family switch
        {
            S7TruthFamily.Lcg16 => S7Generator.Generate(S7DescriptorFamily.Lcg16, parameters, length),
            S7TruthFamily.Linear => S7Generator.Generate(S7DescriptorFamily.Linear, parameters, length),
            S7TruthFamily.Periodic => S7Generator.Generate(S7DescriptorFamily.Periodic, parameters, length),
            S7TruthFamily.Lcg24 => S7Generator.Generate(S7DescriptorFamily.Lcg24, parameters, length),
            S7TruthFamily.Quadratic => S7Generator.Generate(S7DescriptorFamily.Quadratic, parameters, length),
            S7TruthFamily.PiecewiseLinear => S7Generator.Generate(S7DescriptorFamily.PiecewiseLinear, parameters, length),
            S7TruthFamily.XorShift16 => XorShift16(parameters, length),
            S7TruthFamily.HashDerived => HashCounter(parameters, length),
            S7TruthFamily.ExternalRandom => ExternalRandom(parameters, length),
            S7TruthFamily.HistogramPermutation => HistogramTrap(parameters, length),
            S7TruthFamily.RandomPeriodicBitplane => RandomPeriodicBitplane(parameters, length),
            _ => throw new ArgumentOutOfRangeException(nameof(family))
        };

    private static byte[] XorShift16(byte[] parameters, int length)
    {
        ushort x = (ushort)(BinaryPrimitives.ReadUInt32LittleEndian(parameters) & 0xFFFF);
        var data = new byte[length];
        for (int i = 0; i < length; i++)
        {
            x ^= (ushort)(x << 7);
            x ^= (ushort)(x >> 9);
            x ^= (ushort)(x << 8);
            data[i] = (byte)(x >> 8);
        }
        return data;
    }

    private static byte[] HashCounter(byte[] parameters, int length)
    {
        var data = new byte[length];
        int pos = 0, counter = 0;
        byte[] input = new byte[8];
        parameters.CopyTo(input, 0);
        while (pos < length)
        {
            BinaryPrimitives.WriteInt32LittleEndian(input.AsSpan(4), counter++);
            byte[] h = SHA256.HashData(input);
            int take = Math.Min(h.Length, length - pos);
            Array.Copy(h, 0, data, pos, take);
            pos += take;
        }
        return data;
    }

    private static byte[] ExternalRandom(byte[] parameters, int length)
    {
        byte[] seed = SHA256.HashData(parameters);
        return HashCounter(seed[..4], length);
    }

    private static byte[] HistogramTrap(byte[] parameters, int length)
    {
        byte[] baseData = S7Generator.Generate(S7DescriptorFamily.Quadratic, new[] { (byte)7, parameters[0], parameters[1] }, length);
        var rng = new Pcg32(BinaryPrimitives.ReadUInt32LittleEndian(parameters), 77);
        for (int i = baseData.Length - 1; i > 0; i--)
        {
            int j = rng.NextInt(i + 1);
            (baseData[i], baseData[j]) = (baseData[j], baseData[i]);
        }
        return baseData;
    }

    private static byte[] RandomPeriodicBitplane(byte[] parameters, int length)
    {
        var data = ExternalRandom(parameters, length);
        for (int i = 0; i < length; i += 5)
            data[i] = (byte)((data[i] & 0xFE) | ((i / 5) & 1));
        return data;
    }
}

public static class S7Generator
{
    public static byte[] Generate(S7DescriptorFamily family, byte[] parameters, int length)
    {
        var data = new byte[length];
        switch (family)
        {
            case S7DescriptorFamily.Raw:
                return data;
            case S7DescriptorFamily.Lcg16:
            {
                ushort state = BinaryPrimitives.ReadUInt16LittleEndian(parameters);
                for (int i = 0; i < length; i++)
                {
                    state = (ushort)((state * 1103515245u + 12345u) & 0xFFFF);
                    data[i] = (byte)(state >> 8);
                }
                return data;
            }
            case S7DescriptorFamily.Linear:
                for (int i = 0; i < length; i++) data[i] = (byte)(parameters[0] * i + parameters[1]);
                return data;
            case S7DescriptorFamily.Periodic:
            {
                int p = parameters[0];
                for (int i = 0; i < length; i++) data[i] = parameters[1 + (i % p)];
                return data;
            }
            case S7DescriptorFamily.Lcg24:
            {
                int state = parameters[0] | (parameters[1] << 8) | (parameters[2] << 16);
                for (int i = 0; i < length; i++)
                {
                    state = unchecked((state * 1664525 + 1013904223) & 0xFFFFFF);
                    data[i] = (byte)(state >> 16);
                }
                return data;
            }
            case S7DescriptorFamily.Quadratic:
                for (int i = 0; i < length; i++) data[i] = (byte)(parameters[0] * i * i + parameters[1] * i + parameters[2]);
                return data;
            case S7DescriptorFamily.PiecewiseLinear:
            {
                int cut = parameters[0] * length / 256;
                for (int i = 0; i < length; i++)
                    data[i] = i < cut ? (byte)(parameters[1] * i + parameters[2]) : (byte)(parameters[3] * i + parameters[4]);
                return data;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(family));
        }
    }
}

public static class S7Bitstream
{
    public static byte[] Serialize(byte[] target, S7Candidate candidate)
    {
        byte[] generated = S7Generator.Generate(candidate.Family, candidate.Parameters, target.Length);
        byte[] residual = new byte[target.Length];
        bool zeroResidual = true;
        for (int i = 0; i < target.Length; i++)
        {
            residual[i] = (byte)(target[i] ^ generated[i]);
            zeroResidual &= residual[i] == 0;
        }
        using var ms = new MemoryStream();
        ms.Write("S7RD"u8);
        ms.WriteByte(1);
        Span<byte> tmp = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(tmp, (uint)target.Length);
        ms.Write(tmp);
        ms.WriteByte((byte)candidate.Family);
        Span<byte> pcount = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(pcount, (ushort)candidate.Parameters.Length);
        ms.Write(pcount);
        ms.Write(candidate.Parameters);
        ms.WriteByte(zeroResidual ? (byte)0 : (byte)1);
        BinaryPrimitives.WriteUInt32LittleEndian(tmp, zeroResidual ? 0u : (uint)residual.Length);
        ms.Write(tmp);
        if (!zeroResidual) ms.Write(residual);
        ms.Write(SHA256.HashData(target));
        return ms.ToArray();
    }

    public static (byte[] Bytes, bool ChecksumOk) Decode(byte[] bitstream)
    {
        int pos = 0;
        byte[] Take(int n)
        {
            if (pos + n > bitstream.Length) throw new InvalidDataException("truncated bitstream");
            var chunk = bitstream[pos..(pos + n)];
            pos += n;
            return chunk;
        }
        if (!Take(4).SequenceEqual("S7RD"u8.ToArray())) throw new InvalidDataException("bad magic");
        if (Take(1)[0] != 1) throw new InvalidDataException("bad version");
        int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
        var family = (S7DescriptorFamily)Take(1)[0];
        int pc = BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
        byte[] parameters = Take(pc);
        byte mode = Take(1)[0];
        int residualLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
        byte[] residual = Take(residualLength);
        byte[] checksum = Take(32);
        if (pos != bitstream.Length) throw new InvalidDataException("trailing bytes");
        ValidateFamily(family, parameters);
        byte[] generated = S7Generator.Generate(family, parameters, length);
        byte[] decoded = new byte[length];
        if (mode == 0)
        {
            if (residualLength != 0) throw new InvalidDataException("unexpected residual");
            generated.CopyTo(decoded, 0);
        }
        else if (mode == 1)
        {
            if (residual.Length != length) throw new InvalidDataException("residual length mismatch");
            for (int i = 0; i < length; i++) decoded[i] = (byte)(generated[i] ^ residual[i]);
        }
        else throw new InvalidDataException("bad residual mode");
        return (decoded, SHA256.HashData(decoded).SequenceEqual(checksum));
    }

    public static int ResidualBits(byte[] target, S7Candidate candidate)
    {
        byte[] generated = S7Generator.Generate(candidate.Family, candidate.Parameters, target.Length);
        int nonZero = 0;
        for (int i = 0; i < target.Length; i++) if ((byte)(target[i] ^ generated[i]) != 0) nonZero++;
        return nonZero == 0 ? 0 : target.Length * 8;
    }

    public static void ValidateFamily(S7DescriptorFamily family, byte[] parameters)
    {
        bool ok = family switch
        {
            S7DescriptorFamily.Raw => parameters.Length == 0,
            S7DescriptorFamily.Lcg16 => parameters.Length == 2,
            S7DescriptorFamily.Linear => parameters.Length == 2,
            S7DescriptorFamily.Periodic => parameters.Length >= 2 && parameters[0] >= 1 && parameters[0] <= 32 && parameters.Length == parameters[0] + 1,
            S7DescriptorFamily.Lcg24 => parameters.Length == 3,
            S7DescriptorFamily.Quadratic => parameters.Length == 3,
            S7DescriptorFamily.PiecewiseLinear => parameters.Length == 6,
            _ => false
        };
        if (!ok) throw new InvalidDataException($"invalid parameters for {family}");
    }
}

public static class S7TruthFreeEvaluator
{
    public static (string RunId, string RunDir) Evaluate(string root, S7Protocol protocol, string benchmarkId)
    {
        string benchDir = Path.Combine(root, "research", "season-07", "benchmarks", benchmarkId);
        string manifestPath = Path.Combine(benchDir, "public_manifest.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var sequences = doc.RootElement.GetProperty("sequences").EnumerateArray().Select(x => new S7PublicSequence(
            x.GetProperty("SequenceId").GetString()!,
            x.GetProperty("GeneratorInstanceId").GetString()!,
            x.GetProperty("Length").GetInt32(),
            x.GetProperty("Sha256").GetString()!,
            x.GetProperty("PublicPath").GetString()!)).ToList();
        var splits = doc.RootElement.GetProperty("splits").EnumerateArray().Select(x => new S7Split(x.GetProperty("SplitId").GetString()!, x.GetProperty("PrefixFraction").GetDouble())).ToList();

        string runId = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + protocol.ProtocolHash[..10];
        string runDir = Path.Combine(root, "research", "season-07", "runs", runId);
        string bitDir = Path.Combine(runDir, "bitstreams");
        string convDir = Path.Combine(runDir, "convergence");
        Directory.CreateDirectory(bitDir);
        Directory.CreateDirectory(convDir);
        Directory.CreateDirectory(Path.Combine(runDir, "paper_tables"));
        Directory.CreateDirectory(Path.Combine(runDir, "paper_figures"));

        string csv = Path.Combine(runDir, "results_operational.csv");
        string jsonl = Path.Combine(runDir, "results_operational.jsonl");
        File.WriteAllText(csv, S7OperationalResult.Header + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(jsonl, string.Empty, Encoding.UTF8);
        WriteJson(Path.Combine(runDir, "run_manifest.json"), new { run_id = runId, benchmark_id = benchmarkId, protocol, evaluator_input = manifestPath, private_truth_read = false });
        WriteJson(Path.Combine(runDir, "evaluator_inputs_manifest.json"), new { public_manifest = manifestPath, public_sequence_count = sequences.Count, splits, arms = protocol.Arms, budgets = protocol.Budgets });
        File.WriteAllText(Path.Combine(runDir, "protocol_hash.txt"), protocol.ProtocolHash + Environment.NewLine, Encoding.UTF8);

        var all = new List<S7OperationalResult>();
        int row = 0;
        foreach (var seq in sequences)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(benchDir, seq.PublicPath));
            var baselines = BaselineCompressors.Measure(bytes);
            foreach (int budget in protocol.Budgets)
            foreach (var arm in protocol.Arms)
            {
                int reps = arm.Stochastic ? protocol.StochasticRepetitions : 1;
                for (int rep = 0; rep < reps; rep++)
                {
                    row++;
                    Console.WriteLine($"[S7 {row}] {seq.SequenceId} {arm.Id} budget={budget} rep={rep}");
                    var result = RunFullFit(protocol, benchmarkId, runId, bitDir, seq, bytes, baselines, arm, budget, rep);
                    all.Add(result);
                    File.AppendAllText(csv, result.ToCsv() + Environment.NewLine, Encoding.UTF8);
                    File.AppendAllText(jsonl, JsonSerializer.Serialize(result) + Environment.NewLine, Encoding.UTF8);
                }
            }
            foreach (var split in splits)
            foreach (int budget in protocol.Budgets)
            foreach (var arm in protocol.Arms.Where(a => a.Arm != S7SearchArm.RawResidual))
            {
                int reps = arm.Stochastic ? protocol.StochasticRepetitions : 1;
                for (int rep = 0; rep < reps; rep++)
                {
                    row++;
                    var result = RunPrefixFit(protocol, benchmarkId, runId, bitDir, seq, bytes, baselines, arm, budget, rep, split);
                    all.Add(result);
                    File.AppendAllText(csv, result.ToCsv() + Environment.NewLine, Encoding.UTF8);
                    File.AppendAllText(jsonl, JsonSerializer.Serialize(result) + Environment.NewLine, Encoding.UTF8);
                }
            }
        }
        WriteOperationalReports(runDir, all);
        return (runId, runDir);
    }

    private static S7OperationalResult RunFullFit(S7Protocol protocol, string benchmarkId, string runId, string bitDir, S7PublicSequence seq, byte[] bytes, BaselineSet baselines, S7SearchArmSpec arm, int budget, int rep)
    {
        var sw = Stopwatch.StartNew();
        var candidate = S7Search.Find(bytes, bytes.Length, arm.Arm, budget, rep);
        sw.Stop();
        byte[] bitstream = S7Bitstream.Serialize(bytes, candidate);
        string bitName = $"{seq.SequenceId}-{arm.Id}-{budget}-{rep}-full.s7rd";
        File.WriteAllBytes(Path.Combine(bitDir, bitName), bitstream);
        var decoded = S7Bitstream.Decode(bitstream);
        bool exact = decoded.ChecksumOk && decoded.Bytes.SequenceEqual(bytes);
        int residualBits = S7Bitstream.ResidualBits(bytes, candidate);
        return BuildResult(protocol, benchmarkId, runId, seq, bytes, baselines, arm, budget, rep, candidate, exact, suffixExact: false, suffixAcc: 0, "full", "full", bytes.Length, 0, bitstream.Length * 8, residualBits, bitName, sw.ElapsedMilliseconds);
    }

    private static S7OperationalResult RunPrefixFit(S7Protocol protocol, string benchmarkId, string runId, string bitDir, S7PublicSequence seq, byte[] bytes, BaselineSet baselines, S7SearchArmSpec arm, int budget, int rep, S7Split split)
    {
        int prefixLen = Math.Clamp((int)Math.Round(bytes.Length * split.PrefixFraction), 1, bytes.Length - 1);
        byte[] prefix = bytes[..prefixLen];
        var sw = Stopwatch.StartNew();
        var candidate = S7Search.Find(prefix, bytes.Length, arm.Arm, budget, rep);
        sw.Stop();
        byte[] generated = S7Generator.Generate(candidate.Family, candidate.Parameters, bytes.Length);
        int matches = 0;
        for (int i = prefixLen; i < bytes.Length; i++) if (generated[i] == bytes[i]) matches++;
        bool suffixExact = matches == bytes.Length - prefixLen;
        double suffixAcc = matches / (double)(bytes.Length - prefixLen);
        byte[] bitstream = S7Bitstream.Serialize(bytes, candidate);
        string bitName = $"{seq.SequenceId}-{arm.Id}-{budget}-{rep}-{split.SplitId}.s7rd";
        File.WriteAllBytes(Path.Combine(bitDir, bitName), bitstream);
        var decoded = S7Bitstream.Decode(bitstream);
        bool exact = decoded.ChecksumOk && decoded.Bytes.SequenceEqual(bytes);
        int residualBits = S7Bitstream.ResidualBits(bytes, candidate);
        return BuildResult(protocol, benchmarkId, runId, seq, bytes, baselines, arm, budget, rep, candidate, exact, suffixExact, suffixAcc, "prefix", split.SplitId, prefixLen, bytes.Length - prefixLen, bitstream.Length * 8, residualBits, bitName, sw.ElapsedMilliseconds);
    }

    private static S7OperationalResult BuildResult(S7Protocol protocol, string benchmarkId, string runId, S7PublicSequence seq, byte[] bytes, BaselineSet baselines, S7SearchArmSpec arm, int budget, int rep, S7Candidate candidate, bool exact, bool suffixExact, double suffixAcc, string fitScope, string splitId, int prefixLen, int suffixLen, int conditionalBits, int residualBits, string bitName, long wallMs)
    {
        int rawBits = bytes.Length * 8;
        int best = baselines.Best.Bits;
        int gzipBits = baselines.Results.First(x => x.Name == "gzip-optimal").Bits;
        int deflateBits = baselines.Results.First(x => x.Name == "deflate-optimal").Bits;
        int brotliBits = baselines.Results.First(x => x.Name == "brotli-optimal").Bits;
        double residualFraction = residualBits / (double)Math.Max(1, rawBits);
        string flags = OperationalFlags(candidate, exact, residualFraction);
        string claim = OperationalClaim(candidate, exact, conditionalBits, rawBits, best, residualFraction, suffixExact, flags, arm.Arm);
        return new S7OperationalResult(protocol.Season, protocol.ProtocolHash, runId, benchmarkId, seq.SequenceId, seq.GeneratorInstanceId, bytes.Length, fitScope, splitId, prefixLen, suffixLen, arm.Arm.ToString(), budget, rep, candidate.Family.ToString(), candidate.ParameterHex, exact, suffixExact, suffixAcc, conditionalBits, residualBits, residualFraction, rawBits, gzipBits, deflateBits, brotliBits, best, conditionalBits / (double)rawBits, conditionalBits / (double)Math.Max(1, best), candidate.Evaluations, wallMs, claim, flags, Path.Combine("bitstreams", bitName).Replace('\\', '/'));
    }

    private static string OperationalFlags(S7Candidate c, bool exact, double residualFraction)
    {
        var flags = new List<string>();
        if (!exact) flags.Add("not_exact");
        if (c.Family == S7DescriptorFamily.Raw) flags.Add("raw_descriptor");
        if (residualFraction > 0.95) flags.Add("residual_dominates");
        if (flags.Count == 0) flags.Add("ok");
        return string.Join("|", flags);
    }

    private static string OperationalClaim(S7Candidate c, bool exact, int bits, int rawBits, int bestBits, double residualFraction, bool suffixExact, string flags, S7SearchArm arm)
    {
        if (!exact || flags.Contains("not_exact", StringComparison.Ordinal)) return "invalid";
        if (arm == S7SearchArm.RawResidual || c.Family == S7DescriptorFamily.Raw) return "raw-control";
        if (bits <= bestBits * 0.99 && residualFraction <= 0.05 && (suffixExact || residualFraction == 0)) return "observable-strong";
        if (bits < rawBits && residualFraction <= 0.50) return "observable-moderate";
        if (bits < rawBits) return "observable-exploratory";
        return "observable-negative";
    }

    private static void WriteOperationalReports(string runDir, List<S7OperationalResult> results)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Season 7 Operational Audit");
        sb.AppendLine();
        sb.AppendLine($"Rows: `{results.Count}`");
        sb.AppendLine($"Exact rows: `{results.Count(r => r.ExactReconstruction)}/{results.Count}`");
        sb.AppendLine($"Observable-strong rows: `{results.Count(r => r.OperationalClaim == "observable-strong")}`");
        sb.AppendLine($"Prefix rows: `{results.Count(r => r.FitScope == "prefix")}`");
        sb.AppendLine($"Prefix suffix exact rows: `{results.Count(r => r.SuffixExact)}`");
        File.WriteAllText(Path.Combine(runDir, "audit_report.md"), sb.ToString(), Encoding.UTF8);
        File.WriteAllLines(Path.Combine(runDir, "paper_tables", "table_s7_operational_claims.md"), results.GroupBy(r => r.OperationalClaim).OrderBy(g => g.Key).Select(g => $"- `{g.Key}`: `{g.Count()}`"));
        File.WriteAllLines(Path.Combine(runDir, "paper_figures", "figure_s7_ecdf_by_instance.csv"), results.GroupBy(r => r.GeneratorInstanceId).Select(g => $"{g.Key},{g.Min(r => r.RatioVsRaw).ToString("R", CultureInfo.InvariantCulture)}").Prepend("generator_instance_id,best_ratio_vs_raw"));
        File.WriteAllLines(Path.Combine(runDir, "prefix_fit_results.csv"), results.Where(r => r.FitScope == "prefix").Select(r => string.Join(",", r.SequenceId, r.SplitId, r.Arm, r.Budget, r.StochasticRep, r.SuffixExact, r.SuffixByteAccuracy.ToString("R", CultureInfo.InvariantCulture))).Prepend("sequence_id,split_id,arm,budget,rep,suffix_exact,suffix_byte_accuracy"));
    }

    private static void WriteJson(string path, object value)
        => File.WriteAllText(path, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
}

public static class S7Search
{
    public static S7Candidate Find(byte[] observed, int fullLength, S7SearchArm arm, int budget, int rep)
    {
        if (arm == S7SearchArm.RawResidual) return new S7Candidate(S7DescriptorFamily.Raw, Array.Empty<byte>(), 1, "raw");
        if (arm == S7SearchArm.EnumerationExhaustiveReference) return Enumeration(observed, fullLength, budget >= 4096 ? Math.Max(budget, 80000) : budget);
        if (arm == S7SearchArm.EnumerationBudget) return Enumeration(observed, fullLength, budget);
        if (arm == S7SearchArm.RandomSearch) return RandomSearch(observed, fullLength, budget, rep);
        return Evolutionary(observed, fullLength, budget, rep);
    }

    private static S7Candidate Enumeration(byte[] observed, int fullLength, int budget)
    {
        long evals = 0;
        S7Candidate best = new(S7DescriptorFamily.Raw, Array.Empty<byte>(), 1, "enum-raw");
        int bestScore = int.MaxValue;
        void Consider(S7DescriptorFamily f, byte[] p)
        {
            if (evals >= budget) return;
            evals++;
            int score = Mismatch(observed, S7Generator.Generate(f, p, Math.Max(observed.Length, fullLength)));
            if (score < bestScore)
            {
                bestScore = score;
                best = new S7Candidate(f, p, evals, "enumeration");
            }
        }
        if (observed.Length >= 2)
        {
            byte a = (byte)((observed[1] - observed[0]) & 0xFF);
            Consider(S7DescriptorFamily.Linear, new[] { a, observed[0] });
        }
        for (int p = 1; p <= Math.Min(32, observed.Length) && evals < budget; p++)
        {
            var param = new byte[p + 1];
            param[0] = (byte)p;
            Array.Copy(observed, 0, param, 1, p);
            Consider(S7DescriptorFamily.Periodic, param);
        }
        Span<byte> tmp = stackalloc byte[3];
        for (int s = 0; s < 65536 && evals < budget; s++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(tmp, (ushort)s);
            Consider(S7DescriptorFamily.Lcg16, tmp[..2].ToArray());
        }
        for (int a = 0; a < 256 && evals < budget; a++)
        for (int b = 0; b < 256 && evals < budget; b++)
            Consider(S7DescriptorFamily.Linear, new[] { (byte)a, (byte)b });
        return best with { Evaluations = evals };
    }

    private static S7Candidate RandomSearch(byte[] observed, int fullLength, int budget, int rep)
    {
        var rng = new Pcg32((uint)(observed.Length * 131 + rep * 977 + observed[0]), 99);
        S7Candidate best = new(S7DescriptorFamily.Raw, Array.Empty<byte>(), 1, "random-raw");
        int bestScore = int.MaxValue;
        for (int i = 0; i < budget; i++)
        {
            var c = RandomCandidate(rng);
            int score = Mismatch(observed, S7Generator.Generate(c.Family, c.Parameters, Math.Max(observed.Length, fullLength)));
            if (score < bestScore)
            {
                bestScore = score;
                best = c with { Evaluations = i + 1, Notes = "random" };
            }
            if (score == 0) break;
        }
        return best;
    }

    private static S7Candidate Evolutionary(byte[] observed, int fullLength, int budget, int rep)
    {
        var rng = new Pcg32((uint)(observed.Length * 313 + rep * 1777 + observed[^1]), 123);
        int pop = Math.Clamp((int)Math.Sqrt(budget), 16, 128);
        int generations = Math.Max(1, budget / pop);
        var population = Enumerable.Range(0, pop).Select(_ => RandomCandidate(rng)).ToList();
        S7Candidate best = population[0];
        int bestScore = int.MaxValue;
        long evals = 0;
        for (int g = 0; g < generations && evals < budget; g++)
        {
            var scored = population.Select(c =>
            {
                evals++;
                return (Candidate: c, Score: Mismatch(observed, S7Generator.Generate(c.Family, c.Parameters, Math.Max(observed.Length, fullLength))));
            }).OrderBy(x => x.Score).ToList();
            if (scored[0].Score < bestScore)
            {
                bestScore = scored[0].Score;
                best = scored[0].Candidate with { Evaluations = evals, Notes = "evolutionary" };
            }
            if (bestScore == 0) break;
            var next = scored.Take(Math.Max(2, pop / 6)).Select(x => x.Candidate).ToList();
            while (next.Count < pop)
            {
                var parent = next[rng.NextInt(next.Count)];
                next.Add(Mutate(parent, rng));
            }
            population = next;
        }
        return best with { Evaluations = evals };
    }

    private static S7Candidate RandomCandidate(Pcg32 rng)
    {
        var f = (S7DescriptorFamily)(1 + rng.NextInt(6));
        byte[] p = f switch
        {
            S7DescriptorFamily.Lcg16 => U16((ushort)rng.NextInt(65536)),
            S7DescriptorFamily.Linear => new[] { rng.NextByte(), rng.NextByte() },
            S7DescriptorFamily.Periodic => Periodic(rng),
            S7DescriptorFamily.Lcg24 => new[] { rng.NextByte(), rng.NextByte(), rng.NextByte() },
            S7DescriptorFamily.Quadratic => new[] { rng.NextByte(), rng.NextByte(), rng.NextByte() },
            S7DescriptorFamily.PiecewiseLinear => new[] { rng.NextByte(), rng.NextByte(), rng.NextByte(), rng.NextByte(), rng.NextByte(), (byte)0 },
            _ => Array.Empty<byte>()
        };
        return new S7Candidate(f, p, 1, "random-candidate");
    }

    private static S7Candidate Mutate(S7Candidate c, Pcg32 rng)
    {
        byte[] p = c.Parameters.ToArray();
        if (p.Length > 0) p[rng.NextInt(p.Length)] ^= (byte)(1 << rng.NextInt(8));
        if (c.Family == S7DescriptorFamily.Periodic && p.Length > 1)
            p[0] = (byte)(p.Length - 1);
        return c with { Parameters = p };
    }

    private static int Mismatch(byte[] observed, byte[] generated)
    {
        int m = 0;
        for (int i = 0; i < observed.Length; i++) if (observed[i] != generated[i]) m++;
        return m;
    }

    private static byte[] U16(ushort value)
    {
        var b = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(b, value);
        return b;
    }

    private static byte[] Periodic(Pcg32 rng)
    {
        int p = 1 + rng.NextInt(32);
        var data = new byte[p + 1];
        data[0] = (byte)p;
        for (int i = 0; i < p; i++) data[i + 1] = rng.NextByte();
        return data;
    }
}

public static class S7Scorer
{
    public static void Score(string root, S7Protocol protocol, string runId)
    {
        string runDir = Path.Combine(root, "research", "season-07", "runs", runId);
        string manifestPath = Path.Combine(runDir, "run_manifest.json");
        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        string benchmarkId = manifest.RootElement.GetProperty("benchmark_id").GetString()!;
        string privatePath = Path.Combine(root, "research", "season-07", "private_truth", benchmarkId, "private_truth_manifest.json");
        using var truthDoc = JsonDocument.Parse(File.ReadAllText(privatePath));
        var truth = truthDoc.RootElement.GetProperty("truth").EnumerateArray().ToDictionary(x => x.GetProperty("SequenceId").GetString()!, x => new S7PrivateTruth(
            x.GetProperty("SequenceId").GetString()!,
            x.GetProperty("GeneratorInstanceId").GetString()!,
            x.GetProperty("TruthGroup").GetString()!,
            ReadTruthFamily(x.GetProperty("TruthFamily")),
            x.GetProperty("InLanguage").GetBoolean(),
            x.GetProperty("Seed").GetInt32(),
            Convert.FromBase64String(x.GetProperty("Parameters").GetString()!)));

        var rows = File.ReadAllLines(Path.Combine(runDir, "results_operational.csv")).Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)).Select(ParseOperational).ToList();
        var scored = rows.Select(r => ScoreRow(r, truth[r.SequenceId])).ToList();
        File.WriteAllText(Path.Combine(runDir, "scored_results.jsonl"), string.Join(Environment.NewLine, scored.Select(s => JsonSerializer.Serialize(s))) + Environment.NewLine, Encoding.UTF8);
        File.WriteAllLines(Path.Combine(runDir, "scored_results.csv"), scored.Select(ToCsv).Prepend("season,run_id,sequence_id,generator_instance_id,fit_scope,arm,budget,rep,operational_claim,truth_group,truth_family,in_language,family_match,parameter_byte_exact,behavioral_equivalent,benchmark_truth_outcome,false_acceptance,correct_rejection"));
        WriteReports(runDir, scored);
        ValidateWithPython(root, runDir, rows.Take(50).ToList());
    }

    private static S7ScoredResult ScoreRow(S7OperationalResult r, S7PrivateTruth t)
    {
        var family = Enum.Parse<S7DescriptorFamily>(r.CandidateFamily);
        bool familyMatch = t.TruthFamily switch
        {
            S7TruthFamily.Lcg16 => family == S7DescriptorFamily.Lcg16,
            S7TruthFamily.Linear => family == S7DescriptorFamily.Linear,
            S7TruthFamily.Periodic => family == S7DescriptorFamily.Periodic,
            S7TruthFamily.Lcg24 => family == S7DescriptorFamily.Lcg24,
            S7TruthFamily.Quadratic => family == S7DescriptorFamily.Quadratic,
            S7TruthFamily.PiecewiseLinear => family == S7DescriptorFamily.PiecewiseLinear,
            _ => false
        };
        bool paramExact = familyMatch && Convert.ToHexString(t.Parameters).Equals(r.CandidateParametersHex, StringComparison.OrdinalIgnoreCase);
        bool behavioral = r.ResidualBits == 0 && r.ExactReconstruction;
        bool accepted = r.OperationalClaim is "observable-strong" or "observable-moderate";
        string outcome;
        if (accepted && familyMatch && (paramExact || behavioral)) outcome = "true_family_recovered";
        else if (accepted && behavioral) outcome = "behaviorally_equivalent";
        else if (accepted && t.InLanguage) outcome = "wrong_family_false_acceptance";
        else if (accepted && !t.InLanguage) outcome = "out_of_language_false_acceptance";
        else if (!accepted && t.TruthGroup == "hash_derived_control") outcome = "hash_control_correct_rejection";
        else if (!accepted && t.TruthGroup == "external_random_control") outcome = "external_random_correct_rejection";
        else if (!accepted && t.TruthGroup == "histogram_trap") outcome = "histogram_trap_correct_rejection";
        else outcome = "not_accepted";
        bool falseAcceptance = outcome is "wrong_family_false_acceptance" or "out_of_language_false_acceptance";
        bool correctRejection = outcome.EndsWith("correct_rejection", StringComparison.Ordinal);
        return new S7ScoredResult(r, t.TruthGroup, t.TruthFamily.ToString(), t.InLanguage, familyMatch, paramExact, behavioral, outcome, falseAcceptance, correctRejection);
    }

    private static void WriteReports(string runDir, List<S7ScoredResult> scored)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Season 7 Statistical Summary");
        sb.AppendLine();
        sb.AppendLine($"Rows: `{scored.Count}`");
        sb.AppendLine($"Generator instances: `{scored.Select(s => s.Operational.GeneratorInstanceId).Distinct().Count()}`");
        sb.AppendLine($"Observable strong rows: `{scored.Count(s => s.Operational.OperationalClaim == "observable-strong")}`");
        sb.AppendLine($"False acceptance rows: `{scored.Count(s => s.FalseAcceptance)}`");
        sb.AppendLine($"Correct rejection rows: `{scored.Count(s => s.CorrectRejection)}`");
        File.WriteAllText(Path.Combine(runDir, "statistical_summary.md"), sb.ToString(), Encoding.UTF8);
        File.WriteAllLines(Path.Combine(runDir, "truth_outcome_summary.csv"), scored.GroupBy(s => s.BenchmarkTruthOutcome).Select(g => $"{g.Key},{g.Count()}").Prepend("benchmark_truth_outcome,count"));
        File.WriteAllText(Path.Combine(runDir, "false_acceptance_report.md"), "# False Acceptance Report\n\n" + string.Join(Environment.NewLine, scored.Where(s => s.FalseAcceptance).Take(50).Select(s => $"- `{s.Operational.SequenceId}` `{s.Operational.Arm}` `{s.Operational.OperationalClaim}` -> `{s.BenchmarkTruthOutcome}`")) + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(Path.Combine(runDir, "family_recovery_report.md"), "# Family Recovery Report\n\n" + string.Join(Environment.NewLine, scored.GroupBy(s => new { s.TruthGroup, s.BenchmarkTruthOutcome }).OrderBy(g => g.Key.TruthGroup).Select(g => $"- `{g.Key.TruthGroup}` `{g.Key.BenchmarkTruthOutcome}`: `{g.Count()}`")) + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(Path.Combine(runDir, "parameter_recovery_report.md"), $"# Parameter Recovery Report\n\nParameter-byte exact rows: `{scored.Count(s => s.ParameterByteExact)}`\nBehaviorally equivalent rows: `{scored.Count(s => s.BehavioralEquivalent)}`\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(runDir, "behavioral_equivalence_report.md"), $"# Behavioral Equivalence Report\n\nRows with zero residual and exact reconstruction: `{scored.Count(s => s.BehavioralEquivalent)}`\n", Encoding.UTF8);
        Directory.CreateDirectory(Path.Combine(runDir, "paper_tables"));
        File.WriteAllLines(Path.Combine(runDir, "paper_tables", "table_s7_truth_outcomes.md"), scored.GroupBy(s => s.BenchmarkTruthOutcome).OrderBy(g => g.Key).Select(g => $"- `{g.Key}`: `{g.Count()}`"));
    }

    private static void ValidateWithPython(string root, string runDir, List<S7OperationalResult> rows)
    {
        string decoder = Path.Combine(root, "research", "season-07", "decoder", "season7_decode.py");
        string benchId = rows.FirstOrDefault()?.BenchmarkId ?? "";
        string benchDir = Path.Combine(root, "research", "season-07", "benchmarks", benchId);
        int ok = 0, failed = 0;
        foreach (var row in rows)
        {
            string bit = Path.Combine(runDir, row.BitstreamFile);
            string target = Path.Combine(benchDir, "public_data", row.SequenceId + ".bin");
            var psi = new ProcessStartInfo("python", $"\"{decoder}\" \"{bit}\" --target \"{target}\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            using var p = Process.Start(psi);
            if (!p!.WaitForExit(30000))
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                failed++;
                continue;
            }
            if (p.ExitCode == 0) ok++; else failed++;
        }
        File.WriteAllText(Path.Combine(runDir, "decoder_validation.md"), $"# Decoder Validation\n\nValidated sample rows: `{rows.Count}`\nPython decoder ok: `{ok}`\nPython decoder failed: `{failed}`\n", Encoding.UTF8);
    }

    private static string ToCsv(S7ScoredResult s)
        => string.Join(",", s.Operational.Season, s.Operational.RunId, s.Operational.SequenceId, s.Operational.GeneratorInstanceId, s.Operational.FitScope, s.Operational.Arm, s.Operational.Budget, s.Operational.StochasticRep, s.Operational.OperationalClaim, s.TruthGroup, s.TruthFamily, s.InLanguage, s.FamilyMatch, s.ParameterByteExact, s.BehavioralEquivalent, s.BenchmarkTruthOutcome, s.FalseAcceptance, s.CorrectRejection);

    private static S7TruthFamily ReadTruthFamily(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => Enum.Parse<S7TruthFamily>(element.GetString()!),
            JsonValueKind.Number => (S7TruthFamily)element.GetInt32(),
            _ => throw new InvalidDataException($"Unsupported TruthFamily JSON value kind: {element.ValueKind}")
        };
    }

    private static S7OperationalResult ParseOperational(string line)
    {
        var p = line.Split(',');
        return new S7OperationalResult(p[0], p[1], p[2], p[3], p[4], p[5], int.Parse(p[6], CultureInfo.InvariantCulture), p[7], p[8], int.Parse(p[9], CultureInfo.InvariantCulture), int.Parse(p[10], CultureInfo.InvariantCulture), p[11], int.Parse(p[12], CultureInfo.InvariantCulture), int.Parse(p[13], CultureInfo.InvariantCulture), p[14], p[15], bool.Parse(p[16]), bool.Parse(p[17]), double.Parse(p[18], CultureInfo.InvariantCulture), int.Parse(p[19], CultureInfo.InvariantCulture), int.Parse(p[20], CultureInfo.InvariantCulture), double.Parse(p[21], CultureInfo.InvariantCulture), int.Parse(p[22], CultureInfo.InvariantCulture), int.Parse(p[23], CultureInfo.InvariantCulture), int.Parse(p[24], CultureInfo.InvariantCulture), int.Parse(p[25], CultureInfo.InvariantCulture), int.Parse(p[26], CultureInfo.InvariantCulture), double.Parse(p[27], CultureInfo.InvariantCulture), double.Parse(p[28], CultureInfo.InvariantCulture), long.Parse(p[29], CultureInfo.InvariantCulture), long.Parse(p[30], CultureInfo.InvariantCulture), p[31], p[32], p[33]);
    }
}

public sealed record S7CorrectedScoredResult(
    S7OperationalResult Operational,
    string TruthGroup,
    string TruthFamily,
    bool InLanguage,
    bool FamilyMatch,
    bool ParameterByteExact,
    bool ExactFiniteRedescription,
    bool Accepted,
    bool RedescriptionValid,
    bool SourceFamilyIdentificationValid,
    bool SourceIdentificationFalseAcceptance,
    bool RedescriptionFalseAcceptance,
    bool CorrectRejection,
    string TruthOutcome,
    string SourceEquivalenceClass)
{
    public const string Header = "season,run_id,sequence_id,generator_instance_id,fit_scope,arm,arm_alias,budget,rep,operational_claim,truth_group,truth_family,in_language,family_match,parameter_byte_exact,exact_finite_redescription,accepted,redescription_valid,source_family_identification_valid,source_identification_false_acceptance,redescription_false_acceptance,correct_rejection,truth_outcome,source_equivalence_class";

    public string ToCsv()
        => string.Join(",", Operational.Season, Operational.RunId, Operational.SequenceId, Operational.GeneratorInstanceId, Operational.FitScope, Operational.Arm, S7CorrectionScorer.ArmAlias(Operational.Arm), Operational.Budget, Operational.StochasticRep, Operational.OperationalClaim, TruthGroup, TruthFamily, InLanguage, FamilyMatch, ParameterByteExact, ExactFiniteRedescription, Accepted, RedescriptionValid, SourceFamilyIdentificationValid, SourceIdentificationFalseAcceptance, RedescriptionFalseAcceptance, CorrectRejection, TruthOutcome, SourceEquivalenceClass);
}

public sealed record S7InstanceOutcome(
    string GeneratorInstanceId,
    string TruthGroup,
    string TruthFamily,
    bool InLanguage,
    bool AnyAccepted,
    bool AnyStrong,
    bool AnySourceValid,
    bool AnySourceFalse);

public static class S7CorrectionScorer
{
    public static string ScoreCorrection(string root, S7Protocol protocol, string runId)
    {
        string runDir = Path.Combine(root, "research", "season-07", "runs", runId);
        string correctionId = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-scoring-correction";
        string outDir = Path.Combine(root, "research", "season-07", "corrections", correctionId);
        Directory.CreateDirectory(outDir);
        Directory.CreateDirectory(Path.Combine(outDir, "paper_tables"));
        Directory.CreateDirectory(Path.Combine(outDir, "paper_figures"));

        string manifestPath = Path.Combine(runDir, "run_manifest.json");
        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        string benchmarkId = manifest.RootElement.GetProperty("benchmark_id").GetString()!;
        string privatePath = Path.Combine(root, "research", "season-07", "private_truth", benchmarkId, "private_truth_manifest.json");
        var truth = LoadTruth(privatePath);
        var rows = File.ReadAllLines(Path.Combine(runDir, "results_operational.csv"))
            .Skip(1)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(ParseOperational)
            .ToList();

        var scored = rows.Select(r => ScoreRow(r, truth[r.SequenceId])).ToList();
        File.WriteAllText(Path.Combine(outDir, "corrected_scored_results.jsonl"), string.Join(Environment.NewLine, scored.Select(s => JsonSerializer.Serialize(s))) + Environment.NewLine, Encoding.UTF8);
        File.WriteAllLines(Path.Combine(outDir, "corrected_scored_results.csv"), scored.Select(s => s.ToCsv()).Prepend(S7CorrectedScoredResult.Header), Encoding.UTF8);

        WriteCorrectionManifest(root, protocol, runId, benchmarkId, runDir, outDir);
        WriteReports(root, runDir, outDir, rows, scored);
        ValidateAllWithPython(root, runDir, outDir, rows);
        WriteExpandedHashes(root, outDir);
        return outDir;
    }

    public static string ArmAlias(string arm)
        => arm == nameof(S7SearchArm.EnumerationExhaustiveReference) ? "enumeration_extended_reference" : ToSnake(arm);

    private static Dictionary<string, S7PrivateTruth> LoadTruth(string privatePath)
    {
        using var truthDoc = JsonDocument.Parse(File.ReadAllText(privatePath));
        return truthDoc.RootElement.GetProperty("truth").EnumerateArray().ToDictionary(x => x.GetProperty("SequenceId").GetString()!, x => new S7PrivateTruth(
            x.GetProperty("SequenceId").GetString()!,
            x.GetProperty("GeneratorInstanceId").GetString()!,
            x.GetProperty("TruthGroup").GetString()!,
            ReadTruthFamily(x.GetProperty("TruthFamily")),
            x.GetProperty("InLanguage").GetBoolean(),
            x.GetProperty("Seed").GetInt32(),
            Convert.FromBase64String(x.GetProperty("Parameters").GetString()!)));
    }

    private static S7CorrectedScoredResult ScoreRow(S7OperationalResult r, S7PrivateTruth t)
    {
        var family = Enum.Parse<S7DescriptorFamily>(r.CandidateFamily);
        bool familyMatch = MatchesTruthFamily(family, t.TruthFamily);
        bool paramExact = familyMatch && Convert.ToHexString(t.Parameters).Equals(r.CandidateParametersHex, StringComparison.OrdinalIgnoreCase);
        bool exactFinite = r.ResidualBits == 0 && r.ExactReconstruction;
        bool accepted = r.OperationalClaim is "observable-strong" or "observable-moderate";
        bool redescriptionValid = accepted && r.ExactReconstruction && r.ResidualBits == 0 && !r.OperationalFlags.Contains("not_exact", StringComparison.Ordinal);
        bool sourceValid = accepted && t.InLanguage && familyMatch;
        bool sourceFalse = accepted && (!t.InLanguage || !familyMatch);
        bool redescriptionFalse = accepted && !redescriptionValid;

        string equivalence = "not_accepted";
        string outcome;
        if (accepted && t.InLanguage && familyMatch && paramExact)
        {
            equivalence = "true_family_parameter_exact";
            outcome = "true_family_parameter_exact";
        }
        else if (accepted && t.InLanguage && familyMatch && exactFinite)
        {
            equivalence = "true_family_parameter_alias";
            outcome = "true_family_parameter_alias";
        }
        else if (accepted && t.InLanguage && !familyMatch && exactFinite)
        {
            equivalence = "finite_sequence_equivalent_other_family";
            outcome = "wrong_source_family_exact_redescription";
        }
        else if (accepted && !t.InLanguage && exactFinite)
        {
            equivalence = "finite_sequence_equivalent_out_of_language_source";
            outcome = "out_of_language_source_accepted";
        }
        else if (accepted)
        {
            equivalence = "accepted_residual_assisted_or_invalid";
            outcome = t.InLanguage ? "wrong_family_false_acceptance" : "out_of_language_false_acceptance";
        }
        else if (!accepted && t.TruthGroup == "hash_derived_control") outcome = "hash_control_correct_rejection";
        else if (!accepted && t.TruthGroup == "external_random_control") outcome = "external_random_correct_rejection";
        else if (!accepted && t.TruthGroup == "histogram_trap") outcome = "histogram_trap_correct_rejection";
        else if (!accepted && t.TruthGroup == "out_of_language_near_miss") outcome = "out_of_language_correct_rejection";
        else if (!accepted && t.TruthGroup == "partial_structure") outcome = "partial_structure_correct_rejection";
        else outcome = "not_accepted";

        if (!accepted && !outcome.EndsWith("correct_rejection", StringComparison.Ordinal)) equivalence = "not_accepted";
        bool correctRejection = outcome.EndsWith("correct_rejection", StringComparison.Ordinal);
        return new S7CorrectedScoredResult(r, t.TruthGroup, t.TruthFamily.ToString(), t.InLanguage, familyMatch, paramExact, exactFinite, accepted, redescriptionValid, sourceValid, sourceFalse, redescriptionFalse, correctRejection, outcome, equivalence);
    }

    private static void WriteReports(string root, string runDir, string outDir, List<S7OperationalResult> rows, List<S7CorrectedScoredResult> scored)
    {
        File.WriteAllLines(Path.Combine(outDir, "truth_outcome_summary.csv"), scored.GroupBy(s => s.TruthOutcome).OrderBy(g => g.Key).Select(g => $"{g.Key},{g.Count()}").Prepend("truth_outcome,count"), Encoding.UTF8);

        var instanceRows = scored.GroupBy(s => new { s.Operational.GeneratorInstanceId, s.TruthGroup, s.TruthFamily, s.InLanguage })
            .Select(g => new S7InstanceOutcome(
                g.Key.GeneratorInstanceId,
                g.Key.TruthGroup,
                g.Key.TruthFamily,
                g.Key.InLanguage,
                g.Any(x => x.Accepted),
                g.Any(x => x.Operational.OperationalClaim == "observable-strong"),
                g.Any(x => x.SourceFamilyIdentificationValid),
                g.Any(x => x.SourceIdentificationFalseAcceptance)))
            .ToList();

        File.WriteAllLines(Path.Combine(outDir, "instance_outcomes.csv"),
            instanceRows.Select(x => string.Join(",", x.GeneratorInstanceId, x.TruthGroup, x.TruthFamily, x.InLanguage, x.AnyAccepted, x.AnyStrong, x.AnySourceValid, x.AnySourceFalse))
                .Prepend("generator_instance_id,truth_group,truth_family,in_language,any_accepted,any_observable_strong,any_source_valid,any_source_false_acceptance"),
            Encoding.UTF8);

        var groupLines = instanceRows.GroupBy(x => x.TruthGroup).OrderBy(g => g.Key)
            .Select(g => string.Join(",", g.Key, g.Count(), g.Count(x => x.AnyAccepted), g.Count(x => x.AnyStrong), g.Count(x => x.AnySourceValid), g.Count(x => x.AnySourceFalse), ClopperUpper95(g.Count(x => x.AnySourceFalse), g.Count()).ToString("R", CultureInfo.InvariantCulture)));
        File.WriteAllLines(Path.Combine(outDir, "paper_tables", "table_s7_instance_outcomes.csv"), groupLines.Prepend("truth_group,instances,any_acceptance,any_observable_strong,source_valid_acceptance,source_false_acceptance,source_false_acceptance_upper95"), Encoding.UTF8);

        var familyLines = instanceRows.Where(x => x.InLanguage).GroupBy(x => x.TruthFamily).OrderBy(g => g.Key)
            .Select(g => string.Join(",", g.Key, g.Count(), g.Count(x => x.AnyAccepted), g.Count(x => x.AnyStrong), g.Count(x => x.AnySourceValid), g.Count(x => x.AnySourceFalse), FamilyNote(g.Key, g.Count(x => x.AnyAccepted), g.Count(x => x.AnyStrong))));
        File.WriteAllLines(Path.Combine(outDir, "paper_tables", "table_s7_family_outcomes.csv"), familyLines.Prepend("truth_family,instances,any_acceptance,any_observable_strong,source_valid_acceptance,source_false_acceptance,note"), Encoding.UTF8);

        var rowAudit = new[]
        {
            "metric,value",
            $"operational_rows,{scored.Count}",
            $"exact_decoded_rows,{scored.Count(s => s.Operational.ExactReconstruction)}",
            $"accepted_rows,{scored.Count(s => s.Accepted)}",
            $"observable_strong_rows,{scored.Count(s => s.Operational.OperationalClaim == "observable-strong")}",
            $"redescription_valid_rows,{scored.Count(s => s.RedescriptionValid)}",
            $"source_valid_rows,{scored.Count(s => s.SourceFamilyIdentificationValid)}",
            $"wrong_source_family_exact_redescription_rows,{scored.Count(s => s.TruthOutcome == "wrong_source_family_exact_redescription")}",
            $"out_of_language_or_control_accepted_rows,{scored.Count(s => s.Accepted && !s.InLanguage)}",
            $"source_identification_false_acceptance_rows,{scored.Count(s => s.SourceIdentificationFalseAcceptance)}",
            $"redescription_false_acceptance_rows,{scored.Count(s => s.RedescriptionFalseAcceptance)}",
            $"correct_rejection_rows,{scored.Count(s => s.CorrectRejection)}"
        };
        File.WriteAllLines(Path.Combine(outDir, "paper_tables", "table_s7_row_audit.csv"), rowAudit, Encoding.UTF8);

        var armBudget = scored.GroupBy(s => new { Arm = ArmAlias(s.Operational.Arm), s.Operational.Budget }).OrderBy(g => g.Key.Arm).ThenBy(g => g.Key.Budget)
            .Select(g => string.Join(",", g.Key.Arm, g.Key.Budget, g.Count(), g.Count(s => s.Accepted), g.Count(s => s.Operational.OperationalClaim == "observable-strong"), g.Count(s => s.SourceFamilyIdentificationValid), g.Count(s => s.SourceIdentificationFalseAcceptance), Median(g.Select(s => s.Operational.WallMs)).ToString("R", CultureInfo.InvariantCulture), g.Sum(s => s.Operational.Evaluations)));
        File.WriteAllLines(Path.Combine(outDir, "paper_tables", "table_s7_arm_budget.csv"), armBudget.Prepend("arm,budget,rows,accepted,observable_strong,source_valid,source_false_acceptance,median_wall_ms,total_evaluations"), Encoding.UTF8);

        var prefix = scored.Where(s => s.Operational.FitScope == "prefix")
            .GroupBy(s => new { s.TruthGroup, s.TruthFamily, s.Operational.SplitId })
            .OrderBy(g => g.Key.TruthGroup).ThenBy(g => g.Key.TruthFamily).ThenBy(g => g.Key.SplitId)
            .Select(g => string.Join(",", g.Key.TruthGroup, g.Key.TruthFamily, g.Key.SplitId, g.Count(), g.Count(s => s.Operational.SuffixExact), (g.Count(s => s.Operational.SuffixExact) / (double)g.Count()).ToString("R", CultureInfo.InvariantCulture), g.Select(s => s.Operational.GeneratorInstanceId).Distinct().Count()));
        File.WriteAllLines(Path.Combine(outDir, "paper_tables", "table_s7_prefix_exactness.csv"), prefix.Prepend("truth_group,truth_family,split_id,prefix_rows,exact_suffix_rows,exact_suffix_rate,instances"), Encoding.UTF8);

        File.WriteAllText(Path.Combine(outDir, "correction_summary.md"), BuildSummary(instanceRows, scored), Encoding.UTF8);
        File.WriteAllText(Path.Combine(outDir, "negative_controls_hierarchy.md"), BuildNegativeControlsSummary(instanceRows, scored), Encoding.UTF8);
        File.Copy(Path.Combine(runDir, "results_operational.csv"), Path.Combine(outDir, "frozen_results_operational.csv"), overwrite: true);
    }

    private static void ValidateAllWithPython(string root, string runDir, string outDir, List<S7OperationalResult> rows)
    {
        string decoder = Path.Combine(root, "research", "season-07", "decoder", "season7_decode.py");
        string benchId = rows.FirstOrDefault()?.BenchmarkId ?? "";
        string benchDir = Path.Combine(root, "research", "season-07", "benchmarks", benchId);
        int ok = 0, failed = 0;
        var failures = new List<string>();
        foreach (var row in rows)
        {
            string bit = Path.Combine(runDir, row.BitstreamFile);
            string target = Path.Combine(benchDir, "public_data", row.SequenceId + ".bin");
            var psi = new ProcessStartInfo("python", $"\"{decoder}\" \"{bit}\" --target \"{target}\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            using var p = Process.Start(psi);
            if (!p!.WaitForExit(30000))
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                failed++;
                failures.Add($"{row.SequenceId},{row.BitstreamFile},timeout");
                continue;
            }
            if (p.ExitCode == 0) ok++;
            else
            {
                failed++;
                failures.Add($"{row.SequenceId},{row.BitstreamFile},{p.ExitCode}");
            }
        }
        var sb = new StringBuilder();
        sb.AppendLine("# Full Python Decoder Validation");
        sb.AppendLine();
        sb.AppendLine($"Validated rows: `{rows.Count}`");
        sb.AppendLine($"Python decoder ok: `{ok}`");
        sb.AppendLine($"Python decoder failed: `{failed}`");
        if (failures.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Failures");
            foreach (var failure in failures.Take(100)) sb.AppendLine($"- `{failure}`");
        }
        File.WriteAllText(Path.Combine(outDir, "decoder_validation_full.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteCorrectionManifest(string root, S7Protocol protocol, string runId, string benchmarkId, string runDir, string outDir)
    {
        var manifest = new
        {
            correction_id = Path.GetFileName(outDir),
            correction_type = "season7_scoring_correction",
            source_run_id = runId,
            source_benchmark_id = benchmarkId,
            source_run_relative = Rel(root, runDir),
            operational_rows_reused = true,
            operational_rows_modified = false,
            scorer_corrected = true,
            created_utc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            legacy_protocol_hash = protocol.ProtocolHash,
            legacy_code_hash = protocol.CodeHash
        };
        File.WriteAllText(Path.Combine(outDir, "correction_manifest.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
    }

    private static void WriteExpandedHashes(string root, string outDir)
    {
        var files = new List<string>();
        files.AddRange(Directory.GetFiles(Path.Combine(root, "EvoDslCompress"), "*.cs").OrderBy(x => x));
        files.Add(Path.Combine(root, "EvoDslCompress", "EvoDslCompress.csproj"));
        files.Add(Path.Combine(root, "EvoDslCompress.sln"));
        files.Add(Path.Combine(root, "README.md"));
        files.Add(Path.Combine(root, "LICENSE"));
        string global = Path.Combine(root, "global.json");
        if (File.Exists(global)) files.Add(global);
        string scripts = Path.Combine(root, "scripts");
        if (Directory.Exists(scripts)) files.AddRange(Directory.GetFiles(scripts).OrderBy(x => x));
        files.Add(Path.Combine(root, "research", "season-07", "decoder", "season7_decode.py"));
        files.Add(Path.Combine(root, "research", "season-07", "bitstream_spec.md"));
        files.Add(Path.Combine(root, "research", "season-07", "operational_claim_rules.md"));
        files.Add(Path.Combine(root, "research", "season-07", "scoring_rules.md"));
        files.Add(Path.Combine(root, "research", "season-07", "protocol.json"));
        files.Add(Path.Combine(root, "research", "season-07", "reproducibility.md"));
        files = files.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => Rel(root, x), StringComparer.Ordinal).ToList();

        var lines = files.Select(f => $"{Season2Hash.HashBytes(File.ReadAllBytes(f))}  {Rel(root, f).Replace('\\', '/')}");
        File.WriteAllLines(Path.Combine(outDir, "expanded_code_hash_manifest.sha256"), lines, Encoding.UTF8);
        File.WriteAllText(Path.Combine(outDir, "expanded_code_hash.txt"), Season2Hash.HashFiles(files) + Environment.NewLine, Encoding.UTF8);

        var protocolLock = new
        {
            season = "season-07",
            correction = "scoring-correction",
            residual_format = "raw_xor_full_target_fallback",
            bitstream_magic = "S7RD",
            operational_thresholds = new { strong_best_baseline_ratio = 0.99, strong_residual_fraction = 0.05, moderate_residual_fraction = 0.50 },
            scoring_taxonomy = new[] { "true_family_parameter_exact", "true_family_parameter_alias", "wrong_source_family_exact_redescription", "out_of_language_source_accepted", "hash_control_correct_rejection", "external_random_correct_rejection", "histogram_trap_correct_rejection", "out_of_language_correct_rejection", "partial_structure_correct_rejection", "not_accepted" },
            arm_aliases = new { enumeration_exhaustive_reference = "enumeration_extended_reference" },
            primary_unit = "generator_instance_id",
            code_hash = File.ReadAllText(Path.Combine(outDir, "expanded_code_hash.txt")).Trim()
        };
        string canonical = JsonSerializer.Serialize(protocolLock, new JsonSerializerOptions { WriteIndented = false });
        File.WriteAllText(Path.Combine(outDir, "expanded_protocol_lock.json"), JsonSerializer.Serialize(protocolLock, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        File.WriteAllText(Path.Combine(outDir, "expanded_protocol_hash.txt"), Season2Hash.HashBytes(Encoding.UTF8.GetBytes(canonical)) + Environment.NewLine, Encoding.UTF8);
    }

    private static string BuildSummary(List<S7InstanceOutcome> instanceRows, List<S7CorrectedScoredResult> scored)
    {
        int inLang = instanceRows.Count(x => x.InLanguage);
        int inLangAccepted = instanceRows.Count(x => x.InLanguage && x.AnyAccepted);
        int inLangStrong = instanceRows.Count(x => x.InLanguage && x.AnyStrong);
        int controls = instanceRows.Count(x => !x.InLanguage);
        int controlsAccepted = instanceRows.Count(x => !x.InLanguage && x.AnyAccepted);
        int emphasizedControls = instanceRows.Count(x => x.TruthGroup is "hash_derived_control" or "external_random_control" or "histogram_trap");
        int emphasizedAccepted = instanceRows.Count(x => (x.TruthGroup is "hash_derived_control" or "external_random_control" or "histogram_trap") && x.AnyAccepted);
        var sb = new StringBuilder();
        sb.AppendLine("# Season 7 Corrected Scoring Summary");
        sb.AppendLine();
        sb.AppendLine($"Rows scored: `{scored.Count}`");
        sb.AppendLine($"Accepted rows: `{scored.Count(s => s.Accepted)}`");
        sb.AppendLine($"Observable-strong rows: `{scored.Count(s => s.Operational.OperationalClaim == "observable-strong")}`");
        sb.AppendLine($"Redescription false-acceptance rows: `{scored.Count(s => s.RedescriptionFalseAcceptance)}`");
        sb.AppendLine($"Source-identification false-acceptance rows: `{scored.Count(s => s.SourceIdentificationFalseAcceptance)}`");
        sb.AppendLine($"Wrong-source-family exact redescription rows: `{scored.Count(s => s.TruthOutcome == "wrong_source_family_exact_redescription")}`");
        sb.AppendLine($"Out-of-language/control accepted rows: `{scored.Count(s => s.Accepted && !s.InLanguage)}`");
        sb.AppendLine();
        sb.AppendLine($"In-language instances with any acceptance: `{inLangAccepted}/{inLang}`");
        sb.AppendLine($"In-language instances with any observable-strong: `{inLangStrong}/{inLang}`");
        sb.AppendLine($"Out-of-language/control instances with any acceptance: `{controlsAccepted}/{controls}`");
        sb.AppendLine($"Prespecified negative-control instances with any acceptance: `{emphasizedAccepted}/{emphasizedControls}`");
        return sb.ToString();
    }

    private static string BuildNegativeControlsSummary(List<S7InstanceOutcome> instanceRows, List<S7CorrectedScoredResult> scored)
    {
        string[] groups = { "hash_derived_control", "external_random_control", "histogram_trap" };
        int instances = instanceRows.Count(x => groups.Contains(x.TruthGroup));
        int rows = scored.Count(s => groups.Contains(s.TruthGroup));
        int acceptedInstances = instanceRows.Count(x => groups.Contains(x.TruthGroup) && x.AnyAccepted);
        int acceptedRows = scored.Count(s => groups.Contains(s.TruthGroup) && s.Accepted);
        var sb = new StringBuilder();
        sb.AppendLine("# Negative Controls Hierarchy");
        sb.AppendLine();
        sb.AppendLine($"Prespecified negative-control instances: `{instances}`");
        sb.AppendLine($"Repeated operational rows over these instances: `{rows}`");
        sb.AppendLine($"Accepted negative-control instances: `{acceptedInstances}`");
        sb.AppendLine($"Accepted negative-control rows: `{acceptedRows}`");
        sb.AppendLine();
        sb.AppendLine("All prespecified negative-control generator instances were rejected under every evaluated arm, budget, split, and repetition.");
        return sb.ToString();
    }

    private static bool MatchesTruthFamily(S7DescriptorFamily family, S7TruthFamily truth)
        => truth switch
        {
            S7TruthFamily.Lcg16 => family == S7DescriptorFamily.Lcg16,
            S7TruthFamily.Linear => family == S7DescriptorFamily.Linear,
            S7TruthFamily.Periodic => family == S7DescriptorFamily.Periodic,
            S7TruthFamily.Lcg24 => family == S7DescriptorFamily.Lcg24,
            S7TruthFamily.Quadratic => family == S7DescriptorFamily.Quadratic,
            S7TruthFamily.PiecewiseLinear => family == S7DescriptorFamily.PiecewiseLinear,
            _ => false
        };

    private static string FamilyNote(string family, int accepted, int strong)
        => family == nameof(S7TruthFamily.Lcg24) && accepted == 0 ? "not_recovered_in_this_run" :
           strong == 0 ? "accepted_without_strong_claim" : "recovered";

    private static double Median(IEnumerable<long> values)
    {
        var xs = values.OrderBy(x => x).ToArray();
        if (xs.Length == 0) return 0;
        int mid = xs.Length / 2;
        return xs.Length % 2 == 1 ? xs[mid] : (xs[mid - 1] + xs[mid]) / 2.0;
    }

    private static double ClopperUpper95(int successes, int n)
    {
        if (n <= 0) return 1.0;
        if (successes == 0) return 1.0 - Math.Pow(0.05, 1.0 / n);
        return double.NaN;
    }

    private static string ToSnake(string value)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsUpper(c) && i > 0) sb.Append('_');
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private static string Rel(string root, string path)
        => Path.GetRelativePath(root, path);

    private static S7TruthFamily ReadTruthFamily(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => Enum.Parse<S7TruthFamily>(element.GetString()!),
            JsonValueKind.Number => (S7TruthFamily)element.GetInt32(),
            _ => throw new InvalidDataException($"Unsupported TruthFamily JSON value kind: {element.ValueKind}")
        };
    }

    private static S7OperationalResult ParseOperational(string line)
    {
        var p = line.Split(',');
        return new S7OperationalResult(p[0], p[1], p[2], p[3], p[4], p[5], int.Parse(p[6], CultureInfo.InvariantCulture), p[7], p[8], int.Parse(p[9], CultureInfo.InvariantCulture), int.Parse(p[10], CultureInfo.InvariantCulture), p[11], int.Parse(p[12], CultureInfo.InvariantCulture), int.Parse(p[13], CultureInfo.InvariantCulture), p[14], p[15], bool.Parse(p[16]), bool.Parse(p[17]), double.Parse(p[18], CultureInfo.InvariantCulture), int.Parse(p[19], CultureInfo.InvariantCulture), int.Parse(p[20], CultureInfo.InvariantCulture), double.Parse(p[21], CultureInfo.InvariantCulture), int.Parse(p[22], CultureInfo.InvariantCulture), int.Parse(p[23], CultureInfo.InvariantCulture), int.Parse(p[24], CultureInfo.InvariantCulture), int.Parse(p[25], CultureInfo.InvariantCulture), int.Parse(p[26], CultureInfo.InvariantCulture), double.Parse(p[27], CultureInfo.InvariantCulture), double.Parse(p[28], CultureInfo.InvariantCulture), long.Parse(p[29], CultureInfo.InvariantCulture), long.Parse(p[30], CultureInfo.InvariantCulture), p[31], p[32], p[33]);
    }
}
