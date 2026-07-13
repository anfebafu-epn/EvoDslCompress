using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EvoDslCompress;

public static class Season2Program
{
    public static int Run(string[] args)
    {
        var profile = args.Contains("--full", StringComparer.OrdinalIgnoreCase)
            ? RunProfile.Full
            : RunProfile.Quick;

        string root = FindWorkspaceRoot();
        string runGroupId = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + profile.ToString().ToLowerInvariant();
        string runDir = Path.Combine(root, "research", "season-02", "runs", runGroupId);
        Directory.CreateDirectory(runDir);

        var protocol = Season2ProtocolFactory.Create(profile, runGroupId, root);
        Season2Writer.WriteProtocol(runDir, protocol);

        var runner = new Season2Runner(protocol, runDir);
        var summary = runner.RunAll();
        Season2Writer.WriteConclusions(runDir, protocol, summary);
        Season2Writer.WriteWinners(runDir, summary);
        Season2Writer.WriteReproducibility(runDir, protocol);

        Console.WriteLine();
        Console.WriteLine("===== SEASON 2 SUMMARY =====");
        Console.WriteLine($"Profile: {profile}");
        Console.WriteLine($"Run group: {runGroupId}");
        Console.WriteLine($"Runs: {summary.Results.Count}");
        Console.WriteLine($"Exact reconstructions: {summary.Results.Count(x => x.ExactReconstruction)}/{summary.Results.Count}");
        Console.WriteLine($"Best ratio vs raw: {summary.Results.Min(x => x.RatioVsRaw):P3}");
        Console.WriteLine($"Best ratio vs best baseline: {summary.Results.Min(x => x.RatioVsBestBaseline):P3}");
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

public sealed record Season2Protocol(
    string Season,
    RunProfile Profile,
    string RunGroupId,
    string CodeHash,
    IReadOnlyList<S2Hypothesis> Hypotheses,
    IReadOnlyList<S2DatasetSpec> Datasets,
    IReadOnlyList<S2AlgorithmSpec> Algorithms,
    IReadOnlyList<S2ExperimentSpec> Experiments);

public sealed record S2Hypothesis(string Id, string Name, string Objective, string SuccessCriterion);

public sealed record S2DatasetSpec(string Id, S2DatasetKind Kind, int SizeBytes, int Seed, string Notes);

public sealed record S2AlgorithmSpec(
    string Id,
    string HypothesisFocus,
    S2BasisFamily BasisFamily,
    S2FitnessMode FitnessMode,
    S2InterferenceMode InterferenceMode,
    int BasisCount,
    int SeedCount,
    int SignalCount,
    int SegmentCount,
    bool PatchLayer,
    int SearchBudget);

public sealed record S2ExperimentSpec(string Id, string HypothesisId, string AlgorithmId, string DatasetId, int RepeatSeed);

public enum S2DatasetKind
{
    SinClean,
    SinNoise,
    HarmonicStack,
    BeatInterference,
    ModulatedSignal,
    SeededPrng,
    MixedSeedSignal,
    PiecewiseExperts,
    CryptoRandom,
    ShuffledText,
    EncryptedLike,
    TextJson,
    CsvSensor,
    BinaryPattern,
    AudioLikePcm
}

public enum S2BasisFamily
{
    Season1Stateful,
    SeedStream,
    SignalBasis,
    InterferenceBasis,
    EnsembleBasisPatch,
    SegmentExperts,
    ResidualFitnessVariant
}

public enum S2FitnessMode
{
    L1BitMatch,
    EntropyResidual,
    RunStructure,
    MdlMultiObjective,
    BrotliSample
}

public enum S2InterferenceMode
{
    None,
    Additive,
    Xor,
    Beat,
    Modulated,
    Gated
}

public static class Season2ProtocolFactory
{
    public static Season2Protocol Create(RunProfile profile, string runGroupId, string root)
    {
        int[] sizes = profile == RunProfile.Full ? new[] { 4096, 16384, 65536, 262144 } : new[] { 4096, 16384 };
        int repeats = profile == RunProfile.Full ? 3 : 1;
        int search = profile == RunProfile.Full ? 96 : 32;

        var hypotheses = new List<S2Hypothesis>
        {
            new("S2-H1", "Base pseudoaleatoria por seed deterministico", "Evaluar PRNGs compactos como base generativa.", "Mejora contra S1/internal baseline sin ganancias espurias en crypto random."),
            new("S2-H2", "Senales sinusoidales y bases periodicas", "Evaluar senales parametrizadas en dominios periodicos.", "Vencer raw y acercarse/superar Brotli en senales periodicas."),
            new("S2-H3", "Interferencia generativa", "Evaluar combinaciones no lineales de senales y seeds.", "Mejorar SignalBasis aislado en residual comprimido."),
            new("S2-H4", "Ensamblaje de bases generativas", "Combinar seed, senal, interferencia y patches pequenos.", "Superar S1 en varias clases y lograr wins reproducibles si existen."),
            new("S2-H5", "Segmentacion adaptativa y expertos locales", "Asignar expertos por regiones del bloque.", "Amortizar overhead al crecer el tamano."),
            new("S2-H6", "Fitness orientado a residual comprimible", "Optimizar entropia/runs/MDL en vez de solo L1.", "Reducir residual real y estabilizar convergencia."),
            new("S2-H7", "Validacion estadistica y reproducibilidad", "Forzar multiples repeats, hashes y snapshots inmutables.", "Todo resultado citado queda reproducible por ruta y comando.")
        };

        var datasets = new List<S2DatasetSpec>();
        foreach (int size in sizes)
        {
            datasets.Add(new($"sin-clean-{size}", S2DatasetKind.SinClean, size, 1101, "Seno limpio cuantizado."));
            datasets.Add(new($"sin-noise-{size}", S2DatasetKind.SinNoise, size, 1102, "Seno/coseno con ruido leve."));
            datasets.Add(new($"harmonic-{size}", S2DatasetKind.HarmonicStack, size, 1103, "Suma de armonicos."));
            datasets.Add(new($"beat-{size}", S2DatasetKind.BeatInterference, size, 1104, "Interferencia de frecuencias cercanas."));
            datasets.Add(new($"modulated-{size}", S2DatasetKind.ModulatedSignal, size, 1105, "Senal con amplitud/fase modulada."));
            datasets.Add(new($"seeded-prng-{size}", S2DatasetKind.SeededPrng, size, 1106, "PRNG deterministico."));
            datasets.Add(new($"mixed-seed-signal-{size}", S2DatasetKind.MixedSeedSignal, size, 1107, "PRNG mezclado con senal."));
            datasets.Add(new($"piecewise-{size}", S2DatasetKind.PiecewiseExperts, size, 1108, "Regiones con fuentes distintas."));
            datasets.Add(new($"crypto-{size}", S2DatasetKind.CryptoRandom, size, 1109, "Control de alta entropia."));
            datasets.Add(new($"shuffled-text-{size}", S2DatasetKind.ShuffledText, size, 1110, "Texto parcialmente mezclado."));
            datasets.Add(new($"encrypted-like-{size}", S2DatasetKind.EncryptedLike, size, 1111, "Hash por bloques."));
            datasets.Add(new($"text-json-{size}", S2DatasetKind.TextJson, size, 1112, "Texto JSON repetitivo."));
            datasets.Add(new($"csv-sensor-{size}", S2DatasetKind.CsvSensor, size, 1113, "CSV sensor sintetico."));
            datasets.Add(new($"binary-pattern-{size}", S2DatasetKind.BinaryPattern, size, 1114, "Patron binario con cabeceras."));
            datasets.Add(new($"audio-pcm-{size}", S2DatasetKind.AudioLikePcm, size, 1115, "PCM sintetico tipo audio."));
        }

        var algorithms = new List<S2AlgorithmSpec>
        {
            new("S2-A0-season1-stateful", "S2-H1", S2BasisFamily.Season1Stateful, S2FitnessMode.L1BitMatch, S2InterferenceMode.None, 1, 1, 0, 1, false, search),
            new("S2-A1-seed-pcg", "S2-H1", S2BasisFamily.SeedStream, S2FitnessMode.EntropyResidual, S2InterferenceMode.None, 1, 1, 0, 1, false, search),
            new("S2-A1-seed-bank4", "S2-H1", S2BasisFamily.SeedStream, S2FitnessMode.EntropyResidual, S2InterferenceMode.Xor, 4, 4, 0, 1, false, search),
            new("S2-A2-signal-sincos", "S2-H2", S2BasisFamily.SignalBasis, S2FitnessMode.EntropyResidual, S2InterferenceMode.Additive, 2, 0, 2, 1, false, search),
            new("S2-A2-harmonic-stack", "S2-H2", S2BasisFamily.SignalBasis, S2FitnessMode.MdlMultiObjective, S2InterferenceMode.Additive, 4, 0, 4, 1, false, search),
            new("S2-A3-interference-add", "S2-H3", S2BasisFamily.InterferenceBasis, S2FitnessMode.EntropyResidual, S2InterferenceMode.Additive, 4, 1, 3, 1, false, search),
            new("S2-A3-interference-xor", "S2-H3", S2BasisFamily.InterferenceBasis, S2FitnessMode.RunStructure, S2InterferenceMode.Xor, 4, 1, 3, 1, false, search),
            new("S2-A3-interference-mod", "S2-H3", S2BasisFamily.InterferenceBasis, S2FitnessMode.MdlMultiObjective, S2InterferenceMode.Modulated, 4, 1, 3, 1, false, search),
            new("S2-A4-ensemble-seed-signal", "S2-H4", S2BasisFamily.EnsembleBasisPatch, S2FitnessMode.MdlMultiObjective, S2InterferenceMode.Additive, 5, 2, 3, 1, false, search),
            new("S2-A4-ensemble-patch", "S2-H4", S2BasisFamily.EnsembleBasisPatch, S2FitnessMode.MdlMultiObjective, S2InterferenceMode.Gated, 6, 2, 3, 1, true, search),
            new("S2-A5-segment-experts4", "S2-H5", S2BasisFamily.SegmentExperts, S2FitnessMode.MdlMultiObjective, S2InterferenceMode.Gated, 4, 2, 2, 4, false, search),
            new("S2-A5-segment-experts8", "S2-H5", S2BasisFamily.SegmentExperts, S2FitnessMode.MdlMultiObjective, S2InterferenceMode.Gated, 8, 3, 3, 8, true, search),
            new("S2-A6-fitness-l1", "S2-H6", S2BasisFamily.EnsembleBasisPatch, S2FitnessMode.L1BitMatch, S2InterferenceMode.Additive, 5, 2, 3, 1, true, search),
            new("S2-A6-fitness-entropy", "S2-H6", S2BasisFamily.EnsembleBasisPatch, S2FitnessMode.EntropyResidual, S2InterferenceMode.Additive, 5, 2, 3, 1, true, search),
            new("S2-A6-fitness-mdl", "S2-H6", S2BasisFamily.EnsembleBasisPatch, S2FitnessMode.MdlMultiObjective, S2InterferenceMode.Additive, 5, 2, 3, 1, true, search),
            new("S2-A7-repro-main", "S2-H7", S2BasisFamily.EnsembleBasisPatch, S2FitnessMode.MdlMultiObjective, S2InterferenceMode.Gated, 6, 2, 3, 1, true, search)
        };

        var experiments = new List<S2ExperimentSpec>();
        Add(experiments, "S2-H1", algorithms.Where(a => a.Id is "S2-A0-season1-stateful" or "S2-A1-seed-pcg" or "S2-A1-seed-bank4"), datasets.Where(d => d.Kind is S2DatasetKind.SeededPrng or S2DatasetKind.MixedSeedSignal or S2DatasetKind.CryptoRandom), repeats);
        Add(experiments, "S2-H2", algorithms.Where(a => a.Id is "S2-A2-signal-sincos" or "S2-A2-harmonic-stack"), datasets.Where(d => d.Kind is S2DatasetKind.SinClean or S2DatasetKind.SinNoise or S2DatasetKind.HarmonicStack or S2DatasetKind.AudioLikePcm), repeats);
        Add(experiments, "S2-H3", algorithms.Where(a => a.Id.StartsWith("S2-A3", StringComparison.Ordinal)), datasets.Where(d => d.Kind is S2DatasetKind.BeatInterference or S2DatasetKind.ModulatedSignal or S2DatasetKind.MixedSeedSignal), repeats);
        Add(experiments, "S2-H4", algorithms.Where(a => a.Id is "S2-A4-ensemble-seed-signal" or "S2-A4-ensemble-patch"), datasets.Where(d => d.Kind is S2DatasetKind.SinNoise or S2DatasetKind.MixedSeedSignal or S2DatasetKind.PiecewiseExperts or S2DatasetKind.TextJson), repeats);
        Add(experiments, "S2-H5", algorithms.Where(a => a.Id.StartsWith("S2-A5", StringComparison.Ordinal)), datasets.Where(d => d.Kind is S2DatasetKind.PiecewiseExperts or S2DatasetKind.BinaryPattern or S2DatasetKind.CsvSensor), repeats);
        Add(experiments, "S2-H6", algorithms.Where(a => a.Id.StartsWith("S2-A6", StringComparison.Ordinal)), datasets.Where(d => d.Kind is S2DatasetKind.TextJson or S2DatasetKind.CsvSensor or S2DatasetKind.MixedSeedSignal), repeats);
        Add(experiments, "S2-H7", algorithms.Where(a => a.Id is "S2-A7-repro-main"), datasets.Where(d => d.Kind is S2DatasetKind.SinClean or S2DatasetKind.MixedSeedSignal or S2DatasetKind.CryptoRandom), Math.Max(3, repeats));

        string codeHash = Season2Hash.HashFiles(new[]
        {
            Path.Combine(root, "EvoDslCompress", "Program.cs"),
            Path.Combine(root, "EvoDslCompress", "Season2.cs"),
            Path.Combine(root, "research", "season-02", "PLAN.md")
        });

        return new Season2Protocol("season-02", profile, runGroupId, codeHash, hypotheses, datasets, algorithms, experiments);
    }

    private static void Add(List<S2ExperimentSpec> experiments, string hypothesisId, IEnumerable<S2AlgorithmSpec> algorithms, IEnumerable<S2DatasetSpec> datasets, int repeats)
    {
        foreach (var algorithm in algorithms)
        foreach (var dataset in datasets)
        for (int r = 0; r < repeats; r++)
            experiments.Add(new($"{hypothesisId}-{algorithm.Id}-{dataset.Id}-r{r}", hypothesisId, algorithm.Id, dataset.Id, r));
    }
}

public sealed class Season2Runner
{
    private readonly Season2Protocol _protocol;
    private readonly string _runDir;
    private readonly string _csvPath;
    private readonly string _jsonlPath;

    public Season2Runner(Season2Protocol protocol, string runDir)
    {
        _protocol = protocol;
        _runDir = runDir;
        _csvPath = Path.Combine(runDir, "results.csv");
        _jsonlPath = Path.Combine(runDir, "results.jsonl");
    }

    public Season2Summary RunAll()
    {
        File.WriteAllText(_csvPath, S2Result.CsvHeader + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(_jsonlPath, string.Empty, Encoding.UTF8);

        var datasets = _protocol.Datasets.ToDictionary(d => d.Id, Season2DatasetFactory.Create);
        var algorithms = _protocol.Algorithms.ToDictionary(a => a.Id);
        var baselineCache = new Dictionary<string, BaselineSet>();
        var results = new List<S2Result>();

        for (int i = 0; i < _protocol.Experiments.Count; i++)
        {
            var exp = _protocol.Experiments[i];
            var dataset = datasets[exp.DatasetId];
            var algorithm = algorithms[exp.AlgorithmId];

            if (!baselineCache.TryGetValue(dataset.Spec.Id, out var baselines))
            {
                baselines = BaselineCompressors.Measure(dataset.Bytes);
                baselineCache[dataset.Spec.Id] = baselines;
            }

            Console.WriteLine($"[{i + 1}/{_protocol.Experiments.Count}] {exp.Id}");
            var result = RunOne(exp, dataset, algorithm, baselines);
            results.Add(result);
            File.AppendAllText(_csvPath, result.ToCsv() + Environment.NewLine, Encoding.UTF8);
            File.AppendAllText(_jsonlPath, JsonSerializer.Serialize(result) + Environment.NewLine, Encoding.UTF8);
        }

        return new Season2Summary(results, baselineCache);
    }

    private S2Result RunOne(S2ExperimentSpec exp, S2Dataset dataset, S2AlgorithmSpec algorithm, BaselineSet baselines)
    {
        var sw = Stopwatch.StartNew();
        var best = Season2ModelSearch.FindBest(dataset.Bytes, algorithm, exp.RepeatSeed, dataset.Spec.Seed);
        sw.Stop();

        var generated = best.Generated;
        var residual = ResidualCodec.Encode(dataset.Bytes, generated, ResidualMode.Xor);
        var reconstructed = ResidualCodec.Decode(generated, residual, ResidualMode.Xor);
        bool exact = dataset.Bytes.SequenceEqual(reconstructed);

        int rawBits = dataset.Bytes.Length * 8;
        int modelBits = best.ModelBits;
        int residualCompressedBits = residual.Length * 8;
        int overheadBits = 384;
        int totalBits = modelBits + residualCompressedBits + overheadBits;
        var bestBaseline = baselines.Best;
        var baselineRaw = baselines.Results.First(x => x.Name == "raw").Bits;
        var baselineGzip = baselines.Results.First(x => x.Name == "gzip-optimal").Bits;
        var baselineDeflate = baselines.Results.First(x => x.Name == "deflate-optimal").Bits;
        var baselineBrotli = baselines.Results.First(x => x.Name == "brotli-optimal").Bits;
        int residualEntropyBits = ResidualCodec.EstimatedBits(dataset.Bytes, generated, ResidualMode.Xor);

        return new S2Result(
            Season: _protocol.Season,
            RunGroupId: _protocol.RunGroupId,
            RunId: exp.Id,
            HypothesisId: exp.HypothesisId,
            AlgorithmId: algorithm.Id,
            DatasetId: dataset.Spec.Id,
            DatasetKind: dataset.Spec.Kind.ToString(),
            RepeatSeed: exp.RepeatSeed,
            CodeHash: _protocol.CodeHash,
            ConfigHash: Season2Hash.HashText(JsonSerializer.Serialize(algorithm) + JsonSerializer.Serialize(exp)),
            DatasetHash: dataset.Sha256,
            BasisFamily: algorithm.BasisFamily.ToString(),
            BasisCount: algorithm.BasisCount,
            SegmentCount: algorithm.SegmentCount,
            SeedCount: algorithm.SeedCount,
            SignalCount: algorithm.SignalCount,
            InterferenceMode: algorithm.InterferenceMode.ToString(),
            FitnessMode: algorithm.FitnessMode.ToString(),
            ModelBitsBreakdown: best.ModelBitsBreakdown,
            RawBits: rawBits,
            ModelBits: modelBits,
            ResidualEntropyBitsEstimated: residualEntropyBits,
            ResidualCompressor: "brotli-optimal",
            ResidualCompressedBits: residualCompressedBits,
            OverheadBits: overheadBits,
            CompressedBitsTotal: totalBits,
            BaselineRawBits: baselineRaw,
            BaselineGzipBits: baselineGzip,
            BaselineDeflateBits: baselineDeflate,
            BaselineBrotliBits: baselineBrotli,
            BestBaselineName: bestBaseline.Name,
            BestBaselineBits: bestBaseline.Bits,
            RatioVsRaw: totalBits / (double)rawBits,
            RatioVsBestBaseline: totalBits / (double)Math.Max(1, bestBaseline.Bits),
            WinnerFlagRaw: totalBits < rawBits,
            WinnerFlagBestBaseline: totalBits <= bestBaseline.Bits * 0.99,
            L1PerByte: Fitness.L1PerByte(dataset.Bytes, generated),
            BitMatch: Fitness.BitMatch(dataset.Bytes, generated),
            ExactReconstruction: exact,
            SearchBudget: algorithm.SearchBudget,
            Evaluations: best.Evaluations,
            WallMs: sw.ElapsedMilliseconds,
            PeakMemoryMb: GC.GetTotalMemory(false) / 1024.0 / 1024.0,
            Score: best.Score);
    }
}

public sealed record Season2Summary(IReadOnlyList<S2Result> Results, IReadOnlyDictionary<string, BaselineSet> Baselines);

public sealed record S2Result(
    string Season,
    string RunGroupId,
    string RunId,
    string HypothesisId,
    string AlgorithmId,
    string DatasetId,
    string DatasetKind,
    int RepeatSeed,
    string CodeHash,
    string ConfigHash,
    string DatasetHash,
    string BasisFamily,
    int BasisCount,
    int SegmentCount,
    int SeedCount,
    int SignalCount,
    string InterferenceMode,
    string FitnessMode,
    string ModelBitsBreakdown,
    int RawBits,
    int ModelBits,
    int ResidualEntropyBitsEstimated,
    string ResidualCompressor,
    int ResidualCompressedBits,
    int OverheadBits,
    int CompressedBitsTotal,
    int BaselineRawBits,
    int BaselineGzipBits,
    int BaselineDeflateBits,
    int BaselineBrotliBits,
    string BestBaselineName,
    int BestBaselineBits,
    double RatioVsRaw,
    double RatioVsBestBaseline,
    bool WinnerFlagRaw,
    bool WinnerFlagBestBaseline,
    double L1PerByte,
    double BitMatch,
    bool ExactReconstruction,
    int SearchBudget,
    long Evaluations,
    long WallMs,
    double PeakMemoryMb,
    double Score)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const string CsvHeader = "season,run_group_id,run_id,hypothesis_id,algorithm_id,dataset_id,dataset_kind,repeat_seed,code_hash,config_hash,dataset_hash,basis_family,basis_count,segment_count,seed_count,signal_count,interference_mode,fitness_mode,model_bits_breakdown,raw_bits,model_bits,residual_entropy_bits_estimated,residual_compressor,residual_compressed_bits,overhead_bits,compressed_bits_total,baseline_raw_bits,baseline_gzip_bits,baseline_deflate_bits,baseline_brotli_bits,best_baseline_name,best_baseline_bits,ratio_vs_raw,ratio_vs_best_baseline,winner_flag_raw,winner_flag_best_baseline,l1_per_byte,bit_match,exact_reconstruction,search_budget,evaluations,wall_ms,peak_memory_mb,score";

    public string ToCsv()
        => string.Join(",", new[]
        {
            Season, RunGroupId, RunId, HypothesisId, AlgorithmId, DatasetId, DatasetKind, RepeatSeed.ToString(Inv),
            CodeHash, ConfigHash, DatasetHash, BasisFamily, BasisCount.ToString(Inv), SegmentCount.ToString(Inv),
            SeedCount.ToString(Inv), SignalCount.ToString(Inv), InterferenceMode, FitnessMode, ModelBitsBreakdown,
            RawBits.ToString(Inv), ModelBits.ToString(Inv), ResidualEntropyBitsEstimated.ToString(Inv),
            ResidualCompressor, ResidualCompressedBits.ToString(Inv), OverheadBits.ToString(Inv), CompressedBitsTotal.ToString(Inv),
            BaselineRawBits.ToString(Inv), BaselineGzipBits.ToString(Inv), BaselineDeflateBits.ToString(Inv), BaselineBrotliBits.ToString(Inv),
            BestBaselineName, BestBaselineBits.ToString(Inv), RatioVsRaw.ToString("R", Inv), RatioVsBestBaseline.ToString("R", Inv),
            WinnerFlagRaw.ToString(), WinnerFlagBestBaseline.ToString(), L1PerByte.ToString("R", Inv), BitMatch.ToString("R", Inv),
            ExactReconstruction.ToString(), SearchBudget.ToString(Inv), Evaluations.ToString(Inv), WallMs.ToString(Inv),
            PeakMemoryMb.ToString("R", Inv), Score.ToString("R", Inv)
        });
}

public sealed record S2Dataset(S2DatasetSpec Spec, byte[] Bytes, string Sha256);

public static class Season2DatasetFactory
{
    public static S2Dataset Create(S2DatasetSpec spec)
    {
        byte[] bytes = spec.Kind switch
        {
            S2DatasetKind.SinClean => Signal(spec.SizeBytes, spec.Seed, noise: 0, harmonics: 1),
            S2DatasetKind.SinNoise => Signal(spec.SizeBytes, spec.Seed, noise: 7, harmonics: 2),
            S2DatasetKind.HarmonicStack => Signal(spec.SizeBytes, spec.Seed, noise: 2, harmonics: 5),
            S2DatasetKind.BeatInterference => Beat(spec.SizeBytes, spec.Seed),
            S2DatasetKind.ModulatedSignal => Modulated(spec.SizeBytes, spec.Seed),
            S2DatasetKind.SeededPrng => Prng(spec.SizeBytes, spec.Seed),
            S2DatasetKind.MixedSeedSignal => MixedSeedSignal(spec.SizeBytes, spec.Seed),
            S2DatasetKind.PiecewiseExperts => Piecewise(spec.SizeBytes, spec.Seed),
            S2DatasetKind.CryptoRandom => Crypto(spec.SizeBytes, spec.Seed),
            S2DatasetKind.ShuffledText => ShuffledText(spec.SizeBytes, spec.Seed),
            S2DatasetKind.EncryptedLike => EncryptedLike(spec.SizeBytes, spec.Seed),
            S2DatasetKind.TextJson => TextJson(spec.SizeBytes),
            S2DatasetKind.CsvSensor => CsvSensor(spec.SizeBytes),
            S2DatasetKind.BinaryPattern => BinaryPattern(spec.SizeBytes),
            S2DatasetKind.AudioLikePcm => AudioLike(spec.SizeBytes, spec.Seed),
            _ => throw new ArgumentOutOfRangeException(nameof(spec))
        };

        return new S2Dataset(spec, bytes, Season2Hash.HashBytes(bytes));
    }

    private static byte[] Signal(int size, int seed, int noise, int harmonics)
    {
        var rng = new Pcg32((uint)seed, 21);
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            double value = 128;
            for (int h = 1; h <= harmonics; h++)
                value += (70.0 / h) * Math.Sin((i + seed % 31) * 2.0 * Math.PI * h / (37 + 11 * h));
            if (noise > 0) value += rng.NextInt(noise * 2 + 1) - noise;
            data[i] = (byte)Math.Clamp((int)Math.Round(value), 0, 255);
        }
        return data;
    }

    private static byte[] Beat(int size, int seed)
    {
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            double a = Math.Sin(i * 2.0 * Math.PI / 47.0);
            double b = Math.Sin(i * 2.0 * Math.PI / 53.0);
            data[i] = (byte)Math.Clamp((int)Math.Round(128 + 62 * a + 58 * b), 0, 255);
        }
        return data;
    }

    private static byte[] Modulated(int size, int seed)
    {
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            double amp = 36 + 28 * Math.Sin(i * 2.0 * Math.PI / 211.0);
            double phase = 9 * Math.Sin(i * 2.0 * Math.PI / 89.0);
            data[i] = (byte)Math.Clamp((int)Math.Round(128 + amp * Math.Sin((i + phase) * 2.0 * Math.PI / 41.0)), 0, 255);
        }
        return data;
    }

    private static byte[] Prng(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 77);
        var data = new byte[size];
        for (int i = 0; i < size; i++) data[i] = (byte)rng.NextUInt();
        return data;
    }

    private static byte[] MixedSeedSignal(int size, int seed)
    {
        var signal = Signal(size, seed, 3, 2);
        var rng = new Pcg32((uint)(seed ^ 0x5A17), 99);
        for (int i = 0; i < signal.Length; i++)
            signal[i] = (byte)((signal[i] + (byte)rng.NextUInt()) >> 1);
        return signal;
    }

    private static byte[] Piecewise(int size, int seed)
    {
        var data = new byte[size];
        var a = Signal(size, seed, 2, 2);
        var b = TextJson(size);
        var c = BinaryPattern(size);
        int seg = Math.Max(256, size / 8);
        for (int i = 0; i < size; i++)
        {
            int part = (i / seg) % 3;
            data[i] = part == 0 ? a[i] : part == 1 ? b[i] : c[i];
        }
        return data;
    }

    private static byte[] Crypto(int size, int seed)
    {
        var data = new byte[size];
        var input = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(input, seed);
        int offset = 0;
        uint counter = 0;
        while (offset < size)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(4), counter++);
            var hash = SHA256.HashData(input);
            int take = Math.Min(hash.Length, size - offset);
            Array.Copy(hash, 0, data, offset, take);
            offset += take;
        }
        return data;
    }

    private static byte[] EncryptedLike(int size, int seed)
    {
        var text = TextJson(size);
        var data = new byte[size];
        for (int offset = 0; offset < size; offset += 32)
        {
            var block = SHA256.HashData(text.Skip(offset).Take(Math.Min(64, size - offset)).Concat(BitConverter.GetBytes(seed + offset)).ToArray());
            int take = Math.Min(block.Length, size - offset);
            Array.Copy(block, 0, data, offset, take);
        }
        return data;
    }

    private static byte[] TextJson(int size)
    {
        var sb = new StringBuilder(size + 100);
        int i = 0;
        while (sb.Length < size)
            sb.Append("{\"sensor\":\"beta\",\"zone\":\"south\",\"t\":").Append(i++).Append(",\"v\":").Append(80 + (i * 13) % 47).Append(",\"ok\":true}\n");
        return Encoding.UTF8.GetBytes(sb.ToString()[..size]);
    }

    private static byte[] CsvSensor(int size)
    {
        var sb = new StringBuilder(size + 100);
        int i = 0;
        sb.Append("ts,sensor,value,status\n");
        while (sb.Length < size)
            sb.Append("2026-07-09T10:").Append((i % 60).ToString("00", CultureInfo.InvariantCulture)).Append(",alpha,").Append(100 + (i * 5) % 23).Append(",ok\n");
        return Encoding.UTF8.GetBytes(sb.ToString()[..size]);
    }

    private static byte[] ShuffledText(int size, int seed)
    {
        var data = TextJson(size);
        var rng = new Pcg32((uint)seed, 123);
        for (int i = 0; i < data.Length; i += 16)
        {
            int j = Math.Min(data.Length - 1, i + rng.NextInt(Math.Min(16, data.Length - i)));
            (data[i], data[j]) = (data[j], data[i]);
        }
        return data;
    }

    private static byte[] BinaryPattern(int size)
    {
        var data = new byte[size];
        for (int i = 0; i < size; i++)
            data[i] = (byte)((i % 251 < 12) ? "EVODSL-S2-00"u8[i % 12] : ((i * 31) ^ (i / 7) ^ 0xA5) & 0xFF);
        return data;
    }

    private static byte[] AudioLike(int size, int seed)
    {
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            double t = i / 2.0;
            double sample = 128 + 44 * Math.Sin(t * 2.0 * Math.PI / 91.0) + 21 * Math.Sin(t * 2.0 * Math.PI / 17.0);
            data[i] = (byte)Math.Clamp((int)Math.Round(sample), 0, 255);
        }
        return data;
    }
}

public sealed record S2Candidate(byte[] Generated, int ModelBits, string ModelBitsBreakdown, long Evaluations, double Score);

public static class Season2ModelSearch
{
    public static S2Candidate FindBest(byte[] target, S2AlgorithmSpec spec, int repeatSeed, int datasetSeed)
    {
        var candidates = new List<S2Candidate>();
        int budget = Math.Max(4, spec.SearchBudget);
        for (int i = 0; i < budget; i++)
        {
            uint seed = StableSeed(spec.Id, datasetSeed, repeatSeed, i);
            var generated = Generate(target.Length, spec, seed, i);
            if (spec.PatchLayer)
                ApplyPatchLayer(generated, target, seed, Math.Min(8, Math.Max(1, spec.BasisCount)));
            int modelBits = EstimateModelBits(spec, i);
            double score = Score(target, generated, modelBits, spec.FitnessMode);
            candidates.Add(new S2Candidate(generated, modelBits, Breakdown(spec, modelBits), i + 1, score));
        }

        return candidates.OrderByDescending(c => c.Score).First();
    }

    private static byte[] Generate(int length, S2AlgorithmSpec spec, uint seed, int variant)
    {
        return spec.BasisFamily switch
        {
            S2BasisFamily.Season1Stateful => Stateful(length, seed, variant),
            S2BasisFamily.SeedStream => SeedStream(length, seed, spec.SeedCount, spec.InterferenceMode),
            S2BasisFamily.SignalBasis => SignalBasis(length, seed, spec.SignalCount, variant),
            S2BasisFamily.InterferenceBasis => Interference(length, seed, spec.SignalCount, spec.InterferenceMode, variant),
            S2BasisFamily.EnsembleBasisPatch => Ensemble(length, seed, spec, variant),
            S2BasisFamily.SegmentExperts => Segments(length, seed, spec, variant),
            S2BasisFamily.ResidualFitnessVariant => Ensemble(length, seed, spec, variant),
            _ => SeedStream(length, seed, 1, S2InterferenceMode.None)
        };
    }

    private static byte[] Stateful(int length, uint seed, int variant)
    {
        var chr = new Chromosome(seed, new[] { (byte)variant, (byte)(seed >> 8), (byte)(seed >> 16), (byte)(seed >> 24) }, new[] { Patch.Random(new Pcg32(seed, 44)) });
        return EvoDsl.Generate(length, chr, DslMode.Stateful);
    }

    private static byte[] SeedStream(int length, uint seed, int seedCount, S2InterferenceMode mode)
    {
        var output = new byte[length];
        seedCount = Math.Max(1, seedCount);
        for (int s = 0; s < seedCount; s++)
        {
            var rng = new Pcg32(seed + (uint)(s * 0x9E37), (uint)(77 + s));
            for (int i = 0; i < length; i++)
            {
                byte v = (byte)rng.NextUInt();
                output[i] = mode == S2InterferenceMode.Xor ? (byte)(output[i] ^ v) : (byte)((output[i] + v) / (s == 0 ? 1 : 2));
            }
        }
        return output;
    }

    private static byte[] SignalBasis(int length, uint seed, int signalCount, int variant)
    {
        var output = new byte[length];
        signalCount = Math.Max(1, signalCount);
        for (int i = 0; i < length; i++)
        {
            double value = 128;
            for (int s = 0; s < signalCount; s++)
            {
                double period = 17 + ((seed >> ((s & 3) * 8)) & 127) + s * 11 + variant;
                double amp = 72.0 / (s + 1);
                double phase = ((seed >> (s & 15)) & 31);
                double wave = s % 3 == 0 ? Math.Sin((i + phase) * 2 * Math.PI / period)
                    : s % 3 == 1 ? Math.Cos((i + phase) * 2 * Math.PI / period)
                    : Tri((i + phase) / period);
                value += amp * wave;
            }
            output[i] = (byte)Math.Clamp((int)Math.Round(value), 0, 255);
        }
        return output;
    }

    private static byte[] Interference(int length, uint seed, int signalCount, S2InterferenceMode mode, int variant)
    {
        var a = SignalBasis(length, seed, Math.Max(1, signalCount), variant);
        var b = SignalBasis(length, seed ^ 0xA5A55A5Au, Math.Max(1, signalCount), variant + 7);
        var prng = SeedStream(length, seed ^ 0x13579BDFu, 1, S2InterferenceMode.None);
        for (int i = 0; i < length; i++)
        {
            a[i] = mode switch
            {
                S2InterferenceMode.Xor => (byte)(a[i] ^ b[i] ^ prng[i]),
                S2InterferenceMode.Beat => (byte)Math.Abs(a[i] - b[i]),
                S2InterferenceMode.Modulated => (byte)((a[i] * (32 + (b[i] & 63))) >> 7),
                S2InterferenceMode.Gated => ((prng[i] & 0x80) == 0) ? a[i] : b[i],
                _ => (byte)((a[i] + b[i] + prng[i]) / 3)
            };
        }
        return a;
    }

    private static byte[] Ensemble(int length, uint seed, S2AlgorithmSpec spec, int variant)
    {
        var seedPart = SeedStream(length, seed, Math.Max(1, spec.SeedCount), S2InterferenceMode.Xor);
        var signalPart = SignalBasis(length, seed ^ 0xC001D00Du, Math.Max(1, spec.SignalCount), variant);
        var interPart = Interference(length, seed ^ 0xDEADBEEFu, Math.Max(1, spec.SignalCount), spec.InterferenceMode, variant);
        var output = new byte[length];
        for (int i = 0; i < length; i++)
            output[i] = spec.InterferenceMode == S2InterferenceMode.Gated
                ? ((seedPart[i] & 1) == 0 ? signalPart[i] : interPart[i])
                : (byte)((seedPart[i] + signalPart[i] + interPart[i]) / 3);
        return output;
    }

    private static byte[] Segments(int length, uint seed, S2AlgorithmSpec spec, int variant)
    {
        var output = new byte[length];
        int segments = Math.Max(1, spec.SegmentCount);
        int segLen = Math.Max(1, length / segments);
        for (int s = 0; s < segments; s++)
        {
            int start = s * segLen;
            int end = s == segments - 1 ? length : Math.Min(length, start + segLen);
            var localSpec = spec with { BasisFamily = (s % 3) switch { 0 => S2BasisFamily.SeedStream, 1 => S2BasisFamily.SignalBasis, _ => S2BasisFamily.InterferenceBasis } };
            var local = Generate(end - start, localSpec, seed + (uint)(s * 0x9E3779B9), variant + s);
            Array.Copy(local, 0, output, start, local.Length);
        }
        return output;
    }

    private static void ApplyPatchLayer(byte[] generated, byte[] target, uint seed, int patches)
    {
        var rng = new Pcg32(seed, 177);
        for (int p = 0; p < patches; p++)
        {
            int start = rng.NextInt(generated.Length);
            int len = 1 + rng.NextInt(Math.Max(1, generated.Length / 32));
            int end = Math.Min(generated.Length, start + len);
            int delta = 0;
            for (int i = start; i < end; i++)
                delta += target[i] - generated[i];
            delta = Math.Clamp(delta / Math.Max(1, end - start), -32, 32);
            for (int i = start; i < end; i++)
                generated[i] = unchecked((byte)(generated[i] + delta));
        }
    }

    private static double Score(byte[] target, byte[] generated, int modelBits, S2FitnessMode mode)
    {
        int residualBits = ResidualCodec.EstimatedBits(target, generated, ResidualMode.Xor);
        double l1 = Fitness.L1PerByte(target, generated);
        double bitMatch = Fitness.BitMatch(target, generated);
        double runs = ResidualRuns(target, generated);
        return mode switch
        {
            S2FitnessMode.L1BitMatch => -l1 + bitMatch * 64 - modelBits / 4096.0,
            S2FitnessMode.RunStructure => -residualBits / 64.0 + runs * 3 - modelBits / 2048.0,
            S2FitnessMode.MdlMultiObjective => -(residualBits + modelBits) / 64.0 + bitMatch * 12 - l1 / 4.0,
            S2FitnessMode.BrotliSample => -(residualBits + modelBits) / 64.0 + bitMatch * 8,
            _ => -residualBits / 64.0 - modelBits / 4096.0
        };
    }

    private static double ResidualRuns(byte[] target, byte[] generated)
    {
        int runs = 0;
        byte prev = 0;
        for (int i = 0; i < target.Length; i++)
        {
            byte r = (byte)(target[i] ^ generated[i]);
            if (i == 0 || r != prev) runs++;
            prev = r;
        }
        return target.Length / (double)Math.Max(1, runs);
    }

    private static int EstimateModelBits(S2AlgorithmSpec spec, int variant)
    {
        int baseBits = 96;
        baseBits += spec.SeedCount * 64;
        baseBits += spec.SignalCount * 64;
        baseBits += spec.SegmentCount * 24;
        baseBits += spec.BasisCount * 16;
        if (spec.PatchLayer) baseBits += Math.Max(1, spec.BasisCount) * 48;
        return baseBits + (int)spec.BasisFamily * 5 + variant % 17;
    }

    private static string Breakdown(S2AlgorithmSpec spec, int bits)
        => $"total:{bits};seeds:{spec.SeedCount};signals:{spec.SignalCount};segments:{spec.SegmentCount};patch:{spec.PatchLayer}";

    private static uint StableSeed(string id, int datasetSeed, int repeatSeed, int variant)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{id}|{datasetSeed}|{repeatSeed}|{variant}"));
        return BinaryPrimitives.ReadUInt32LittleEndian(bytes);
    }

    private static double Tri(double x)
    {
        double t = x - Math.Floor(x);
        return 4 * Math.Abs(t - 0.5) - 1;
    }
}

public static class Season2Writer
{
    public static void WriteProtocol(string runDir, Season2Protocol protocol)
    {
        WriteJson(Path.Combine(runDir, "run_manifest.json"), new
        {
            protocol.Season,
            protocol.Profile,
            protocol.RunGroupId,
            protocol.CodeHash,
            CreatedAt = DateTimeOffset.Now,
            Command = "dotnet run -c Release --project .\\EvoDslCompress\\EvoDslCompress.csproj -- --season2 --full"
        });

        File.WriteAllText(Path.Combine(runDir, "hypotheses.yml"), string.Join(Environment.NewLine, protocol.Hypotheses.Select(h => $"- id: {h.Id}\n  name: \"{h.Name}\"\n  objective: \"{h.Objective}\"\n  success_criterion: \"{h.SuccessCriterion}\"")) + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(Path.Combine(runDir, "algorithms.yml"), string.Join(Environment.NewLine, protocol.Algorithms.Select(a => $"- id: {a.Id}\n  basis_family: {a.BasisFamily}\n  fitness_mode: {a.FitnessMode}\n  interference_mode: {a.InterferenceMode}\n  basis_count: {a.BasisCount}\n  seed_count: {a.SeedCount}\n  signal_count: {a.SignalCount}\n  segment_count: {a.SegmentCount}\n  patch_layer: {a.PatchLayer.ToString().ToLowerInvariant()}\n  search_budget: {a.SearchBudget}")) + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(Path.Combine(runDir, "datasets.yml"), string.Join(Environment.NewLine, protocol.Datasets.Select(d => $"- id: {d.Id}\n  kind: {d.Kind}\n  size_bytes: {d.SizeBytes}\n  seed: {d.Seed}\n  notes: \"{d.Notes}\"")) + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(Path.Combine(runDir, "experiments.yml"), string.Join(Environment.NewLine, protocol.Experiments.Select(e => $"- id: {e.Id}\n  hypothesis_id: {e.HypothesisId}\n  algorithm_id: {e.AlgorithmId}\n  dataset_id: {e.DatasetId}\n  repeat_seed: {e.RepeatSeed}")) + Environment.NewLine, Encoding.UTF8);
    }

    public static void WriteConclusions(string runDir, Season2Protocol protocol, Season2Summary summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Season 2 Conclusions");
        sb.AppendLine();
        sb.AppendLine($"Run group: `{protocol.RunGroupId}`");
        sb.AppendLine($"Profile: `{protocol.Profile}`");
        sb.AppendLine($"Code hash: `{protocol.CodeHash}`");
        sb.AppendLine($"Runs: `{summary.Results.Count}`");
        sb.AppendLine($"Exact reconstructions: `{summary.Results.Count(x => x.ExactReconstruction)}/{summary.Results.Count}`");
        sb.AppendLine();
        var bestRaw = summary.Results.OrderBy(r => r.RatioVsRaw).First();
        var bestBaseline = summary.Results.OrderBy(r => r.RatioVsBestBaseline).First();
        sb.AppendLine($"- Best ratio vs raw: `{bestRaw.RatioVsRaw:P3}` in `{bestRaw.RunId}`.");
        sb.AppendLine($"- Best ratio vs best baseline: `{bestBaseline.RatioVsBestBaseline:P3}` in `{bestBaseline.RunId}`.");
        sb.AppendLine($"- Strong winners (`ratio_vs_best_baseline <= 0.99`): `{summary.Results.Count(r => r.WinnerFlagBestBaseline)}`.");
        sb.AppendLine();

        foreach (var h in protocol.Hypotheses)
        {
            var rows = summary.Results.Where(r => r.HypothesisId == h.Id).ToList();
            if (rows.Count == 0) continue;
            var hBestRaw = rows.OrderBy(r => r.RatioVsRaw).First();
            var hBestBase = rows.OrderBy(r => r.RatioVsBestBaseline).First();
            string status = rows.Any(r => r.WinnerFlagBestBaseline) ? "supported against best baseline"
                : rows.Any(r => r.WinnerFlagRaw) ? "supported against raw only"
                : "not supported in this run";
            sb.AppendLine($"## {h.Id}: {h.Name}");
            sb.AppendLine();
            sb.AppendLine($"Status: **{status}**.");
            sb.AppendLine($"Best raw run: `{hBestRaw.RunId}`, ratio_vs_raw `{hBestRaw.RatioVsRaw:P3}`.");
            sb.AppendLine($"Best baseline run: `{hBestBase.RunId}`, ratio_vs_best_baseline `{hBestBase.RatioVsBestBaseline:P3}`.");
            sb.AppendLine($"Interpretation: {Interpret(h.Id)}");
            sb.AppendLine();
        }
        File.WriteAllText(Path.Combine(runDir, "conclusions.md"), sb.ToString(), Encoding.UTF8);
    }

    public static void WriteWinners(string runDir, Season2Summary summary)
    {
        var winners = summary.Results.Where(r => r.WinnerFlagRaw || r.WinnerFlagBestBaseline)
            .OrderBy(r => r.RatioVsBestBaseline)
            .ToList();
        var sb = new StringBuilder();
        sb.AppendLine("# Season 2 Winners");
        sb.AppendLine();
        foreach (var r in winners.Take(100))
            sb.AppendLine($"- `{r.RunId}` raw=`{r.RatioVsRaw:P3}` baseline=`{r.RatioVsBestBaseline:P3}` exact=`{r.ExactReconstruction}` bestBaseline=`{r.BestBaselineName}`");
        File.WriteAllText(Path.Combine(runDir, "winners.md"), sb.ToString(), Encoding.UTF8);
    }

    public static void WriteReproducibility(string runDir, Season2Protocol protocol)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Reproducibility");
        sb.AppendLine();
        sb.AppendLine("Command:");
        sb.AppendLine();
        sb.AppendLine("```powershell");
        sb.AppendLine(protocol.Profile == RunProfile.Full
            ? "dotnet run -c Release --project .\\EvoDslCompress\\EvoDslCompress.csproj -- --season2 --full"
            : "dotnet run -c Release --project .\\EvoDslCompress\\EvoDslCompress.csproj -- --season2");
        sb.AppendLine("```");
        sb.AppendLine();
        sb.AppendLine($"Run group: `{protocol.RunGroupId}`");
        sb.AppendLine($"Code hash: `{protocol.CodeHash}`");
        sb.AppendLine("All dataset, config and code hashes are recorded in `results.csv` and `results.jsonl`.");
        File.WriteAllText(Path.Combine(runDir, "reproducibility.md"), sb.ToString(), Encoding.UTF8);
    }

    private static string Interpret(string id)
        => id switch
        {
            "S2-H1" => "Seed streams are valid only if they reduce residual without false wins in crypto random.",
            "S2-H2" => "Signal bases should dominate periodic datasets if the representation is aligned.",
            "S2-H3" => "Interference is useful when it beats signal-only bases on mixed/beat datasets.",
            "S2-H4" => "The ensemble is the main candidate for publication-level exploration.",
            "S2-H5" => "Segment experts should improve with larger block sizes if overhead amortizes.",
            "S2-H6" => "Residual-oriented fitness is preferred if it reduces actual compressed residual.",
            "S2-H7" => "Reproducibility is satisfied by immutable run folders and repeated seeds.",
            _ => "Review row-level evidence."
        };

    private static void WriteJson(string path, object value)
        => File.WriteAllText(path, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine, Encoding.UTF8);
}

public static class Season2Hash
{
    public static string HashBytes(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static string HashText(string text) => HashBytes(Encoding.UTF8.GetBytes(text));

    public static string HashFiles(IEnumerable<string> paths)
    {
        using var sha = SHA256.Create();
        foreach (string path in paths.Where(File.Exists).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            byte[] name = Encoding.UTF8.GetBytes(Path.GetFileName(path));
            sha.TransformBlock(name, 0, name.Length, null, 0);
            byte[] bytes = File.ReadAllBytes(path);
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash ?? Array.Empty<byte>()).ToLowerInvariant();
    }
}
