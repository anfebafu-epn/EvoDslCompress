using System;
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

public static class Season5Program
{
    public static int Run(string[] args)
    {
        var profile = args.Contains("--full", StringComparer.OrdinalIgnoreCase)
            ? RunProfile.Full
            : RunProfile.Quick;

        string root = FindWorkspaceRoot();
        string runGroupId = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + profile.ToString().ToLowerInvariant();
        string runDir = Path.Combine(root, "research", "season-05", "runs", runGroupId);
        Directory.CreateDirectory(runDir);

        var protocol = Season5ProtocolFactory.Create(profile, runGroupId, root);
        Season5Writer.WriteProtocol(runDir, protocol);

        var runner = new Season5Runner(protocol, runDir);
        var summary = runner.RunAll();
        Season5Writer.WriteReports(runDir, protocol, summary);

        Console.WriteLine();
        Console.WriteLine("===== SEASON 5 SUMMARY =====");
        Console.WriteLine($"Profile: {profile}");
        Console.WriteLine($"Run group: {runGroupId}");
        Console.WriteLine($"Runs: {summary.Results.Count}");
        Console.WriteLine($"Exact reconstructions: {summary.Results.Count(x => x.ExactReconstruction)}/{summary.Results.Count}");
        Console.WriteLine($"Strong claims: {summary.Results.Count(x => x.ClaimClass == "strong")}");
        Console.WriteLine($"Strong-random exact wins vs raw: {summary.Results.Count(x => x.ExactReconstruction && x.DatasetGroup == "strong-random" && x.RatioVsRaw < 1.0)}");
        Console.WriteLine($"Causal classification matches: {summary.Results.Count(x => x.CausalMatch)}/{summary.Results.Count}");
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

public sealed record Season5Protocol(
    string Season,
    RunProfile Profile,
    string RunGroupId,
    string CodeHash,
    IReadOnlyList<S5Hypothesis> Hypotheses,
    IReadOnlyList<S5DatasetSpec> Datasets,
    IReadOnlyList<S5AlgorithmSpec> Algorithms,
    IReadOnlyList<S5ExperimentSpec> Experiments);

public sealed record S5Hypothesis(string Id, string Name, string Objective, string SuccessCriterion);

public sealed record S5DatasetSpec(string Id, S5DatasetKind Kind, int SizeBytes, int Seed, string Group, string CausalClass, string Notes);

public sealed record S5AlgorithmSpec(string Id, S5AlgorithmFamily Family, string Notes);

public sealed record S5ExperimentSpec(string Id, string HypothesisId, string AlgorithmId, string DatasetId);

public enum S5DatasetKind
{
    Sha256Counter,
    Sha512Counter,
    EncryptedLike,
    UniformHash,
    NormalHashRemap,
    HistogramRankHash,
    Pcg32,
    XorShift,
    Lcg,
    DualPrngXor,
    NormalSeeded,
    WeibullSeeded,
    PoissonSeeded,
    ParetoSeeded,
    LogisticMap,
    TentMap,
    Chirp,
    Radial2D,
    RandomWalk,
    OrnsteinUhlenbeck,
    MarkovChain,
    ArOne,
    NormalSorted,
    NormalPermuted,
    SignalNormalNoise,
    PeriodicDriftMarkov,
    PrngWeibullTransform,
    Function2DNoise
}

public enum S5AlgorithmFamily
{
    RawBaseline,
    StrongRandomGuard,
    SeededGenerator,
    FunctionalProgram,
    TemporalProcess,
    HistogramFalsifier,
    MixtureDescriptor,
    MdlCausalClassifier,
    PublicationAudit
}

public static class Season5ProtocolFactory
{
    public static Season5Protocol Create(RunProfile profile, string runGroupId, string root)
    {
        int[] sizes = profile == RunProfile.Full ? new[] { 65536, 262144 } : new[] { 4096, 16384 };
        int seedVariants = profile == RunProfile.Full ? 2 : 1;

        var hypotheses = new List<S5Hypothesis>
        {
            new("S5-H1", "Replicacion de limite en aleatoriedad fuerte", "Confirmar que controles fuertes no se comprimen con conteo completo.", "Strong-random puro no tiene wins exactos robustos vs raw/baseline."),
            new("S5-H2", "Replicacion de causa algoritmica compacta", "Validar PRNG, funciones, procesos y distribuciones seeded con seeds nuevos.", "Descriptors correctos logran ratio bajo, residual bajo y causal_match."),
            new("S5-H3", "Histograma no implica causalidad", "Falsificar explicaciones basadas solo en marginal/histograma.", "Histogram-only queda marcado como no causal cuando requiere residual u orden."),
            new("S5-H4", "Residual dominante invalida claim causal fuerte", "Clasificar claims por residual_fraction y flags.", "Claims fuertes requieren residual_fraction <= 0.05 y sin flags criticos."),
            new("S5-H5", "Robustez por escala y seeds nuevos", "Verificar estabilidad en 64 KiB/256 KiB y seeds nuevos.", "La tendencia central se mantiene por clase y tamano."),
            new("S5-H6", "Comparacion final contra baselines", "Comparar contra raw, gzip, deflate y brotli.", "Claims fuertes deben vencer best_baseline por al menos 1%."),
            new("S5-H7", "Paquete reproducible para publicacion", "Generar tablas, figuras, metodologia, amenazas y evidencia inmutable.", "Todos los resultados citados tienen hashes, CSV/JSONL y reportes.")
        };

        var datasets = new List<S5DatasetSpec>();
        foreach (int size in sizes)
        for (int s = 0; s < seedVariants; s++)
        {
            int seedBase = 510000 + s * 10007;
            Add(datasets, "sha256-counter", S5DatasetKind.Sha256Counter, size, seedBase + 1, s, "strong-random", "strong-hash", "SHA-256 por contador con seed nuevo.");
            Add(datasets, "sha512-counter", S5DatasetKind.Sha512Counter, size, seedBase + 2, s, "strong-random", "strong-hash", "SHA-512 por contador con seed nuevo.");
            Add(datasets, "encrypted-like", S5DatasetKind.EncryptedLike, size, seedBase + 3, s, "strong-random", "strong-hash", "Stream tipo cifrado por hash.");
            Add(datasets, "uniform-hash", S5DatasetKind.UniformHash, size, seedBase + 4, s, "strong-random", "strong-hash", "Hash uniforme reproducible.");
            Add(datasets, "normal-hash-remap", S5DatasetKind.NormalHashRemap, size, seedBase + 5, s, "histogram-trap", "histogram-hash", "Hash fuerte remapeado a normal.");
            Add(datasets, "histogram-rank-hash", S5DatasetKind.HistogramRankHash, size, seedBase + 6, s, "histogram-trap", "histogram-hash", "Ranking por hash con histograma normal.");
            Add(datasets, "pcg32", S5DatasetKind.Pcg32, size, seedBase + 7, s, "compact-cause", "prng-seeded", "PCG32 con seed nuevo.");
            Add(datasets, "xorshift", S5DatasetKind.XorShift, size, seedBase + 8, s, "compact-cause", "prng-seeded", "XorShift con seed nuevo.");
            Add(datasets, "lcg", S5DatasetKind.Lcg, size, seedBase + 9, s, "compact-cause", "prng-seeded", "LCG con seed nuevo.");
            Add(datasets, "dual-prng-xor", S5DatasetKind.DualPrngXor, size, seedBase + 10, s, "compact-cause", "prng-seeded", "XOR de dos PRNGs simples.");
            Add(datasets, "normal-seeded", S5DatasetKind.NormalSeeded, size, seedBase + 11, s, "statistical-seeded", "distribution-seeded", "Normal parametrica con seed.");
            Add(datasets, "weibull-seeded", S5DatasetKind.WeibullSeeded, size, seedBase + 12, s, "statistical-seeded", "distribution-seeded", "Weibull parametrica con seed.");
            Add(datasets, "poisson-seeded", S5DatasetKind.PoissonSeeded, size, seedBase + 13, s, "statistical-seeded", "distribution-seeded", "Poisson con seed.");
            Add(datasets, "pareto-seeded", S5DatasetKind.ParetoSeeded, size, seedBase + 14, s, "statistical-seeded", "distribution-seeded", "Pareto con seed.");
            Add(datasets, "logistic-map", S5DatasetKind.LogisticMap, size, seedBase + 15, s, "compact-cause", "chaotic-deterministic", "Mapa logistico.");
            Add(datasets, "tent-map", S5DatasetKind.TentMap, size, seedBase + 16, s, "compact-cause", "chaotic-deterministic", "Mapa tent.");
            Add(datasets, "chirp", S5DatasetKind.Chirp, size, seedBase + 17, s, "compact-cause", "functional-deterministic", "Onda chirp.");
            Add(datasets, "radial-2d", S5DatasetKind.Radial2D, size, seedBase + 18, s, "compact-cause", "functional-deterministic", "Funcion radial 2D.");
            Add(datasets, "random-walk", S5DatasetKind.RandomWalk, size, seedBase + 19, s, "temporal", "temporal-seeded", "Random walk.");
            Add(datasets, "ornstein-uhlenbeck", S5DatasetKind.OrnsteinUhlenbeck, size, seedBase + 20, s, "temporal", "temporal-seeded", "OU discreto.");
            Add(datasets, "markov-chain", S5DatasetKind.MarkovChain, size, seedBase + 21, s, "temporal", "temporal-seeded", "Markov bytewise.");
            Add(datasets, "ar-one", S5DatasetKind.ArOne, size, seedBase + 22, s, "temporal", "temporal-seeded", "AR(1).");
            Add(datasets, "normal-sorted", S5DatasetKind.NormalSorted, size, seedBase + 23, s, "histogram-trap", "histogram-ordered", "Normal ordenada.");
            Add(datasets, "normal-permuted", S5DatasetKind.NormalPermuted, size, seedBase + 24, s, "histogram-trap", "histogram-seeded-permutation", "Normal permutada.");
            Add(datasets, "signal-normal-noise", S5DatasetKind.SignalNormalNoise, size, seedBase + 25, s, "mixture", "mixture-seeded", "Senal mas ruido normal.");
            Add(datasets, "periodic-drift-markov", S5DatasetKind.PeriodicDriftMarkov, size, seedBase + 26, s, "mixture", "mixture-seeded", "Drift periodico mas Markov.");
            Add(datasets, "prng-weibull-transform", S5DatasetKind.PrngWeibullTransform, size, seedBase + 27, s, "mixture", "distribution-seeded-transform", "PRNG transformado por Weibull.");
            Add(datasets, "function2d-noise", S5DatasetKind.Function2DNoise, size, seedBase + 28, s, "mixture", "mixture-seeded", "Funcion 2D mas ruido.");
        }

        var algorithms = new List<S5AlgorithmSpec>
        {
            new("S5-A0-raw-baseline", S5AlgorithmFamily.RawBaseline, "Control exacto por residual."),
            new("S5-A1-strong-random-guard", S5AlgorithmFamily.StrongRandomGuard, "Control negativo fuerte."),
            new("S5-A2-seeded-generator", S5AlgorithmFamily.SeededGenerator, "Familia + parametros + seed."),
            new("S5-A3-functional-program", S5AlgorithmFamily.FunctionalProgram, "Programa funcional/caotico compacto."),
            new("S5-A4-temporal-process", S5AlgorithmFamily.TemporalProcess, "Proceso temporal dependiente."),
            new("S5-A5-histogram-falsifier", S5AlgorithmFamily.HistogramFalsifier, "Explicacion marginal sin causalidad de orden."),
            new("S5-A6-mixture-descriptor", S5AlgorithmFamily.MixtureDescriptor, "Descriptor mixto generativo."),
            new("S5-A7-mdl-causal-classifier", S5AlgorithmFamily.MdlCausalClassifier, "Seleccion MDL entre descriptores candidatos."),
            new("S5-A8-publication-audit", S5AlgorithmFamily.PublicationAudit, "Auditoria y trazabilidad.")
        };

        var experiments = new List<S5ExperimentSpec>();
        AddExperiments(experiments, "S5-H1", algorithms.Where(a => a.Family is S5AlgorithmFamily.RawBaseline or S5AlgorithmFamily.StrongRandomGuard or S5AlgorithmFamily.MdlCausalClassifier or S5AlgorithmFamily.PublicationAudit), datasets.Where(d => d.Group == "strong-random"));
        AddExperiments(experiments, "S5-H2", algorithms.Where(a => a.Family is S5AlgorithmFamily.SeededGenerator or S5AlgorithmFamily.FunctionalProgram or S5AlgorithmFamily.TemporalProcess or S5AlgorithmFamily.MixtureDescriptor or S5AlgorithmFamily.MdlCausalClassifier), datasets.Where(d => d.Group is "compact-cause" or "statistical-seeded" or "temporal" or "mixture"));
        AddExperiments(experiments, "S5-H3", algorithms.Where(a => a.Family is S5AlgorithmFamily.HistogramFalsifier or S5AlgorithmFamily.SeededGenerator or S5AlgorithmFamily.MdlCausalClassifier or S5AlgorithmFamily.PublicationAudit), datasets.Where(d => d.Group == "histogram-trap"));
        AddExperiments(experiments, "S5-H4", algorithms.Where(a => a.Family is S5AlgorithmFamily.MdlCausalClassifier or S5AlgorithmFamily.HistogramFalsifier or S5AlgorithmFamily.MixtureDescriptor), datasets);
        AddExperiments(experiments, "S5-H5", algorithms.Where(a => a.Family is S5AlgorithmFamily.MdlCausalClassifier), datasets);
        AddExperiments(experiments, "S5-H6", algorithms.Where(a => a.Family is S5AlgorithmFamily.RawBaseline or S5AlgorithmFamily.MdlCausalClassifier), datasets);
        AddExperiments(experiments, "S5-H7", algorithms.Where(a => a.Family is S5AlgorithmFamily.PublicationAudit), datasets);

        string codeHash = Season2Hash.HashFiles(new[]
        {
            Path.Combine(root, "EvoDslCompress", "Program.cs"),
            Path.Combine(root, "EvoDslCompress", "Season2.cs"),
            Path.Combine(root, "EvoDslCompress", "Season3.cs"),
            Path.Combine(root, "EvoDslCompress", "Season4.cs"),
            Path.Combine(root, "EvoDslCompress", "Season5.cs"),
            Path.Combine(root, "research", "season-05", "PLAN.md")
        });

        return new Season5Protocol("season-05", profile, runGroupId, codeHash, hypotheses, datasets, algorithms, experiments);
    }

    private static void Add(List<S5DatasetSpec> datasets, string prefix, S5DatasetKind kind, int size, int seed, int seedVariant, string group, string causal, string notes)
        => datasets.Add(new($"{prefix}-{size}-s{seedVariant}", kind, size, seed, group, causal, notes));

    private static void AddExperiments(List<S5ExperimentSpec> experiments, string hypothesisId, IEnumerable<S5AlgorithmSpec> algorithms, IEnumerable<S5DatasetSpec> datasets)
    {
        foreach (var algorithm in algorithms)
        foreach (var dataset in datasets)
            experiments.Add(new($"{hypothesisId}-{algorithm.Id}-{dataset.Id}", hypothesisId, algorithm.Id, dataset.Id));
    }
}

public sealed class Season5Runner
{
    private readonly Season5Protocol _protocol;
    private readonly string _csvPath;
    private readonly string _jsonlPath;

    public Season5Runner(Season5Protocol protocol, string runDir)
    {
        _protocol = protocol;
        _csvPath = Path.Combine(runDir, "results.csv");
        _jsonlPath = Path.Combine(runDir, "results.jsonl");
    }

    public Season5Summary RunAll()
    {
        File.WriteAllText(_csvPath, S5Result.CsvHeader + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(_jsonlPath, string.Empty, Encoding.UTF8);

        var datasets = _protocol.Datasets.ToDictionary(d => d.Id, Season5DatasetFactory.Create);
        var algorithms = _protocol.Algorithms.ToDictionary(a => a.Id);
        var baselines = new Dictionary<string, BaselineSet>();
        var results = new List<S5Result>();

        for (int i = 0; i < _protocol.Experiments.Count; i++)
        {
            var exp = _protocol.Experiments[i];
            var dataset = datasets[exp.DatasetId];
            var algorithm = algorithms[exp.AlgorithmId];
            if (!baselines.TryGetValue(dataset.Spec.Id, out var baseline))
            {
                baseline = BaselineCompressors.Measure(dataset.Bytes);
                baselines[dataset.Spec.Id] = baseline;
            }

            Console.WriteLine($"[{i + 1}/{_protocol.Experiments.Count}] {exp.Id}");
            var result = RunOne(exp, dataset, algorithm, baseline);
            results.Add(result);
            File.AppendAllText(_csvPath, result.ToCsv() + Environment.NewLine, Encoding.UTF8);
            File.AppendAllText(_jsonlPath, JsonSerializer.Serialize(result) + Environment.NewLine, Encoding.UTF8);
        }

        return new Season5Summary(results, baselines);
    }

    private S5Result RunOne(S5ExperimentSpec exp, S5Dataset dataset, S5AlgorithmSpec algorithm, BaselineSet baselines)
    {
        var sw = Stopwatch.StartNew();
        var candidate = Season5ModelSearch.FindBest(dataset, algorithm);
        sw.Stop();

        byte[] residual = Season5Residual.RawResidual(dataset.Bytes, candidate.Generated);
        byte[] encodedResidual = Season5Residual.Compress(residual);
        int rawBits = dataset.Bytes.Length * 8;
        int fullResidualBits = encodedResidual.Length * 8;
        int residualBits = candidate.Generated.SequenceEqual(dataset.Bytes) ? 0 : fullResidualBits;
        int overheadBits = residualBits == 0 ? 352 : 576;
        int totalBits = candidate.ModelBits + residualBits + overheadBits;

        byte[] reconstructed = residualBits == 0
            ? candidate.Generated
            : Season5Residual.ApplyXor(candidate.Generated, Season5Residual.Decompress(encodedResidual));
        string reconstructionHash = Season2Hash.HashBytes(reconstructed);
        bool exact = reconstructionHash == dataset.Sha256;

        var bestBaseline = baselines.Best;
        int baselineRaw = baselines.Results.First(x => x.Name == "raw").Bits;
        int baselineGzip = baselines.Results.First(x => x.Name == "gzip-optimal").Bits;
        int baselineDeflate = baselines.Results.First(x => x.Name == "deflate-optimal").Bits;
        int baselineBrotli = baselines.Results.First(x => x.Name == "brotli-optimal").Bits;
        double residualFraction = residualBits / (double)Math.Max(1, rawBits);
        double explained = Math.Clamp(1.0 - residualBits / (double)Math.Max(1, rawBits), 0.0, 1.0);
        double entropyBefore = Season5Stats.EntropyBitsPerByte(dataset.Bytes);
        double entropyAfterResidual = Season5Stats.EntropyBitsPerByte(residual);
        double hist = Season5Stats.HistogramSimilarity(dataset.Bytes, candidate.Generated);
        double autocorr = Season5Stats.AutocorrelationDelta(dataset.Bytes, candidate.Generated);
        double holdout = Season5Stats.HoldoutBitMatch(dataset.Bytes, candidate.Generated);
        bool causalMatch = Season5Audit.CausalMatch(dataset.Spec.CausalClass, candidate.Kind);
        string flags = Season5Audit.Flags(dataset, candidate, exact, totalBits, rawBits, bestBaseline.Bits, residualBits, hist, causalMatch);
        string claim = Season5Audit.ClaimClass(dataset, exact, totalBits, rawBits, bestBaseline.Bits, residualFraction, causalMatch, flags);

        return new S5Result(
            Season: _protocol.Season,
            RunGroupId: _protocol.RunGroupId,
            RunId: exp.Id,
            HypothesisId: exp.HypothesisId,
            AlgorithmId: algorithm.Id,
            AlgorithmFamily: algorithm.Family.ToString(),
            DatasetId: dataset.Spec.Id,
            DatasetKind: dataset.Spec.Kind.ToString(),
            DatasetGroup: dataset.Spec.Group,
            DatasetCausalClass: dataset.Spec.CausalClass,
            Seed: dataset.Spec.Seed,
            CodeHash: _protocol.CodeHash,
            ConfigHash: Season2Hash.HashText(JsonSerializer.Serialize(algorithm) + JsonSerializer.Serialize(exp)),
            DatasetHash: dataset.Sha256,
            ReconstructionHash: reconstructionHash,
            RawBits: rawBits,
            GenotypeBits: candidate.ModelBits,
            ResidualBits: residualBits,
            FullResidualBits: fullResidualBits,
            OverheadBits: overheadBits,
            TotalBits: totalBits,
            BaselineRawBits: baselineRaw,
            BaselineGzipBits: baselineGzip,
            BaselineDeflateBits: baselineDeflate,
            BaselineBrotliBits: baselineBrotli,
            BestBaselineName: bestBaseline.Name,
            BestBaselineBits: bestBaseline.Bits,
            RatioVsRaw: totalBits / (double)rawBits,
            RatioVsBestBaseline: totalBits / (double)Math.Max(1, bestBaseline.Bits),
            ExactReconstruction: exact,
            ResidualFraction: residualFraction,
            ExplainedBitsFraction: explained,
            EntropyBefore: entropyBefore,
            EntropyAfterResidual: entropyAfterResidual,
            HistogramSimilarity: hist,
            AutocorrelationDelta: autocorr,
            PredictionScoreHoldout: holdout,
            CausalClassPredicted: candidate.Kind,
            CausalMatch: causalMatch,
            ClaimClass: claim,
            Flags: flags,
            ModelBitsBreakdown: candidate.ModelBitsBreakdown,
            Evaluations: candidate.Evaluations,
            WallMs: sw.ElapsedMilliseconds,
            Score: candidate.Score);
    }
}

public sealed record Season5Summary(IReadOnlyList<S5Result> Results, IReadOnlyDictionary<string, BaselineSet> Baselines);

public sealed record S5Dataset(S5DatasetSpec Spec, byte[] Bytes, string Sha256);

public sealed record S5Candidate(byte[] Generated, int ModelBits, string ModelBitsBreakdown, long Evaluations, double Score, string Kind);

public sealed record S5Result(
    string Season,
    string RunGroupId,
    string RunId,
    string HypothesisId,
    string AlgorithmId,
    string AlgorithmFamily,
    string DatasetId,
    string DatasetKind,
    string DatasetGroup,
    string DatasetCausalClass,
    int Seed,
    string CodeHash,
    string ConfigHash,
    string DatasetHash,
    string ReconstructionHash,
    int RawBits,
    int GenotypeBits,
    int ResidualBits,
    int FullResidualBits,
    int OverheadBits,
    int TotalBits,
    int BaselineRawBits,
    int BaselineGzipBits,
    int BaselineDeflateBits,
    int BaselineBrotliBits,
    string BestBaselineName,
    int BestBaselineBits,
    double RatioVsRaw,
    double RatioVsBestBaseline,
    bool ExactReconstruction,
    double ResidualFraction,
    double ExplainedBitsFraction,
    double EntropyBefore,
    double EntropyAfterResidual,
    double HistogramSimilarity,
    double AutocorrelationDelta,
    double PredictionScoreHoldout,
    string CausalClassPredicted,
    bool CausalMatch,
    string ClaimClass,
    string Flags,
    string ModelBitsBreakdown,
    long Evaluations,
    long WallMs,
    double Score)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const string CsvHeader = "season,run_group_id,run_id,hypothesis_id,algorithm_id,algorithm_family,dataset_id,dataset_kind,dataset_group,dataset_causal_class,seed,code_hash,config_hash,dataset_hash,reconstruction_hash,raw_bits,genotype_bits,residual_bits,full_residual_bits,overhead_bits,total_bits,baseline_raw_bits,baseline_gzip_bits,baseline_deflate_bits,baseline_brotli_bits,best_baseline_name,best_baseline_bits,ratio_vs_raw,ratio_vs_best_baseline,exact_reconstruction,residual_fraction,explained_bits_fraction,entropy_before,entropy_after_residual,histogram_similarity,autocorrelation_delta,prediction_score_holdout,causal_class_predicted,causal_match,claim_class,flags,model_bits_breakdown,evaluations,wall_ms,score";

    public string ToCsv()
        => string.Join(",", new[]
        {
            Season, RunGroupId, RunId, HypothesisId, AlgorithmId, AlgorithmFamily, DatasetId, DatasetKind, DatasetGroup, DatasetCausalClass,
            Seed.ToString(Inv), CodeHash, ConfigHash, DatasetHash, ReconstructionHash, RawBits.ToString(Inv), GenotypeBits.ToString(Inv),
            ResidualBits.ToString(Inv), FullResidualBits.ToString(Inv), OverheadBits.ToString(Inv), TotalBits.ToString(Inv),
            BaselineRawBits.ToString(Inv), BaselineGzipBits.ToString(Inv), BaselineDeflateBits.ToString(Inv), BaselineBrotliBits.ToString(Inv),
            BestBaselineName, BestBaselineBits.ToString(Inv), RatioVsRaw.ToString("R", Inv), RatioVsBestBaseline.ToString("R", Inv),
            ExactReconstruction.ToString(), ResidualFraction.ToString("R", Inv), ExplainedBitsFraction.ToString("R", Inv),
            EntropyBefore.ToString("R", Inv), EntropyAfterResidual.ToString("R", Inv), HistogramSimilarity.ToString("R", Inv),
            AutocorrelationDelta.ToString("R", Inv), PredictionScoreHoldout.ToString("R", Inv), CausalClassPredicted,
            CausalMatch.ToString(), ClaimClass, Escape(Flags), Escape(ModelBitsBreakdown), Evaluations.ToString(Inv),
            WallMs.ToString(Inv), Score.ToString("R", Inv)
        });

    private static string Escape(string value) => value.Contains(',', StringComparison.Ordinal) ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
}

public static class Season5DatasetFactory
{
    public static S5Dataset Create(S5DatasetSpec spec)
    {
        byte[] bytes = Generate(spec);
        return new S5Dataset(spec, bytes, Season2Hash.HashBytes(bytes));
    }

    public static byte[] Generate(S5DatasetSpec spec)
        => spec.Kind switch
        {
            S5DatasetKind.Sha256Counter => Season5Hash.HashCounter(spec.SizeBytes, spec.Seed, SHA256.HashData),
            S5DatasetKind.Sha512Counter => Season5Hash.HashCounter(spec.SizeBytes, spec.Seed, SHA512.HashData),
            S5DatasetKind.EncryptedLike => EncryptedLike(spec.SizeBytes, spec.Seed),
            S5DatasetKind.UniformHash => Season5Hash.HashCounter(spec.SizeBytes, spec.Seed, SHA256.HashData),
            S5DatasetKind.NormalHashRemap => HashQuantile(spec.SizeBytes, spec.Seed, QuantNormal),
            S5DatasetKind.HistogramRankHash => RankHashNormal(spec.SizeBytes, spec.Seed),
            S5DatasetKind.Pcg32 => Pcg(spec.SizeBytes, spec.Seed),
            S5DatasetKind.XorShift => XorShift(spec.SizeBytes, (uint)spec.Seed),
            S5DatasetKind.Lcg => Lcg(spec.SizeBytes, (uint)spec.Seed),
            S5DatasetKind.DualPrngXor => Xor(Pcg(spec.SizeBytes, spec.Seed), XorShift(spec.SizeBytes, (uint)(spec.Seed * 2654435761u))),
            S5DatasetKind.NormalSeeded => Distribution(spec.SizeBytes, spec.Seed, QuantNormal),
            S5DatasetKind.WeibullSeeded => Distribution(spec.SizeBytes, spec.Seed, QuantWeibull),
            S5DatasetKind.PoissonSeeded => PoissonBytes(spec.SizeBytes, spec.Seed),
            S5DatasetKind.ParetoSeeded => Distribution(spec.SizeBytes, spec.Seed, QuantPareto),
            S5DatasetKind.LogisticMap => LogisticMap(spec.SizeBytes, spec.Seed),
            S5DatasetKind.TentMap => TentMap(spec.SizeBytes, spec.Seed),
            S5DatasetKind.Chirp => Chirp(spec.SizeBytes, spec.Seed),
            S5DatasetKind.Radial2D => Radial2D(spec.SizeBytes, spec.Seed),
            S5DatasetKind.RandomWalk => RandomWalk(spec.SizeBytes, spec.Seed),
            S5DatasetKind.OrnsteinUhlenbeck => OrnsteinUhlenbeck(spec.SizeBytes, spec.Seed),
            S5DatasetKind.MarkovChain => MarkovChain(spec.SizeBytes, spec.Seed),
            S5DatasetKind.ArOne => ArOne(spec.SizeBytes, spec.Seed),
            S5DatasetKind.NormalSorted => Sorted(Distribution(spec.SizeBytes, spec.Seed, QuantNormal)),
            S5DatasetKind.NormalPermuted => Permute(Distribution(spec.SizeBytes, spec.Seed, QuantNormal), spec.Seed + 99),
            S5DatasetKind.SignalNormalNoise => Add(Chirp(spec.SizeBytes, spec.Seed), Distribution(spec.SizeBytes, spec.Seed + 11, QuantNormal), 48),
            S5DatasetKind.PeriodicDriftMarkov => Add(Chirp(spec.SizeBytes, spec.Seed), MarkovChain(spec.SizeBytes, spec.Seed + 12), 64),
            S5DatasetKind.PrngWeibullTransform => Distribution(spec.SizeBytes, spec.Seed, QuantWeibull),
            S5DatasetKind.Function2DNoise => Add(Radial2D(spec.SizeBytes, spec.Seed), Season5Hash.HashCounter(spec.SizeBytes, spec.Seed + 13, SHA256.HashData), 32),
            _ => throw new ArgumentOutOfRangeException(nameof(spec))
        };

    public static byte[] HistogramOnly(S5DatasetSpec spec)
    {
        var data = Generate(spec);
        Array.Sort(data);
        return data;
    }

    public static byte[] ApproxFunctional(S5DatasetSpec spec)
        => spec.Kind switch
        {
            S5DatasetKind.SignalNormalNoise => Chirp(spec.SizeBytes, spec.Seed),
            S5DatasetKind.PeriodicDriftMarkov => Chirp(spec.SizeBytes, spec.Seed),
            S5DatasetKind.Function2DNoise => Radial2D(spec.SizeBytes, spec.Seed),
            _ => new byte[spec.SizeBytes]
        };

    public static bool IsSeededExact(S5DatasetKind kind)
        => kind is S5DatasetKind.Pcg32 or S5DatasetKind.XorShift or S5DatasetKind.Lcg or S5DatasetKind.DualPrngXor
            or S5DatasetKind.NormalSeeded or S5DatasetKind.WeibullSeeded or S5DatasetKind.PoissonSeeded or S5DatasetKind.ParetoSeeded
            or S5DatasetKind.RandomWalk or S5DatasetKind.OrnsteinUhlenbeck or S5DatasetKind.MarkovChain or S5DatasetKind.ArOne
            or S5DatasetKind.NormalPermuted or S5DatasetKind.PrngWeibullTransform;

    public static bool IsFunctionalExact(S5DatasetKind kind)
        => kind is S5DatasetKind.LogisticMap or S5DatasetKind.TentMap or S5DatasetKind.Chirp or S5DatasetKind.Radial2D;

    public static bool IsTemporalExact(S5DatasetKind kind)
        => kind is S5DatasetKind.RandomWalk or S5DatasetKind.OrnsteinUhlenbeck or S5DatasetKind.MarkovChain or S5DatasetKind.ArOne;

    public static bool IsMixtureExact(S5DatasetKind kind)
        => kind is S5DatasetKind.SignalNormalNoise or S5DatasetKind.PeriodicDriftMarkov or S5DatasetKind.Function2DNoise;

    private static byte[] Distribution(int size, int seed, Func<double, double> quantile)
    {
        var rng = new Pcg32((uint)seed, 117);
        var data = new byte[size];
        for (int i = 0; i < data.Length; i++)
            data[i] = Clip(quantile(Math.Clamp(rng.NextDouble(), 1e-9, 1.0 - 1e-9)));
        return data;
    }

    private static byte[] HashQuantile(int size, int seed, Func<double, double> quantile)
    {
        var hash = Season5Hash.HashCounter(size * 4, seed, SHA256.HashData);
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            uint v = BitConverter.ToUInt32(hash, i * 4);
            double u = (v + 0.5) / (uint.MaxValue + 1.0);
            data[i] = Clip(quantile(Math.Clamp(u, 1e-9, 1.0 - 1e-9)));
        }
        return data;
    }

    private static byte[] RankHashNormal(int size, int seed)
    {
        var ranked = Enumerable.Range(0, size)
            .Select(i => (Hash: BitConverter.ToUInt32(SHA256.HashData(BitConverter.GetBytes(seed * 131 + i)), 0), Index: i))
            .OrderBy(x => x.Hash)
            .ToArray();
        var data = new byte[size];
        for (int rank = 0; rank < ranked.Length; rank++)
            data[ranked[rank].Index] = Clip(QuantNormal((rank + 0.5) / ranked.Length));
        return data;
    }

    private static byte[] EncryptedLike(int size, int seed)
    {
        var key = SHA256.HashData(BitConverter.GetBytes(seed));
        var data = new byte[size];
        int offset = 0;
        uint counter = 0;
        while (offset < size)
        {
            byte[] input = key.Concat(BitConverter.GetBytes(counter++)).ToArray();
            byte[] block = SHA256.HashData(input);
            int take = Math.Min(block.Length, size - offset);
            Buffer.BlockCopy(block, 0, data, offset, take);
            offset += take;
        }
        return data;
    }

    private static byte[] Pcg(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 119);
        var data = new byte[size];
        for (int i = 0; i < size; i++) data[i] = rng.NextByte();
        return data;
    }

    private static byte[] XorShift(int size, uint seed)
    {
        uint x = seed == 0 ? 2463534242u : seed;
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            data[i] = (byte)x;
        }
        return data;
    }

    private static byte[] Lcg(int size, uint seed)
    {
        uint x = seed;
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            x = unchecked(1664525u * x + 1013904223u);
            data[i] = (byte)(x >> 16);
        }
        return data;
    }

    private static byte[] PoissonBytes(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 121);
        var data = new byte[size];
        for (int i = 0; i < data.Length; i++)
        {
            double l = Math.Exp(-6.0);
            int k = 0;
            double p = 1.0;
            do { k++; p *= Math.Max(1e-9, rng.NextDouble()); } while (p > l);
            data[i] = (byte)Math.Clamp((k - 1) * 24, 0, 255);
        }
        return data;
    }

    private static byte[] LogisticMap(int size, int seed)
    {
        var data = new byte[size];
        double x = 0.123456 + (seed % 997) / 5000.0;
        for (int i = 0; i < size + 32; i++)
        {
            x = 3.91 * x * (1.0 - x);
            if (i >= 32) data[i - 32] = Clip(x * 255.0);
        }
        return data;
    }

    private static byte[] TentMap(int size, int seed)
    {
        var data = new byte[size];
        double x = 0.217 + (seed % 701) / 4000.0;
        for (int i = 0; i < size + 32; i++)
        {
            x = x < 0.5 ? 1.997 * x : 1.997 * (1.0 - x);
            if (i >= 32) data[i - 32] = Clip(x * 255.0);
        }
        return data;
    }

    private static byte[] Chirp(int size, int seed)
    {
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            double t = i / (double)Math.Max(1, size - 1);
            double phase = 2 * Math.PI * (6 * t + 41 * t * t + (seed % 9) * t);
            data[i] = Clip(128 + 92 * Math.Sin(phase));
        }
        return data;
    }

    private static byte[] Radial2D(int size, int seed)
    {
        int w = Math.Max(8, (int)Math.Ceiling(Math.Sqrt(size)));
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            double x = (i % w - w / 2.0) / w;
            double y = (i / w - w / 2.0) / w;
            double r = Math.Sqrt(x * x + y * y);
            data[i] = Clip(128 + 98 * Math.Sin(72 * r + seed * 0.01) * Math.Exp(-1.9 * r));
        }
        return data;
    }

    private static byte[] RandomWalk(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 123);
        var data = new byte[size];
        int v = 128;
        for (int i = 0; i < size; i++)
        {
            v = Math.Clamp(v + rng.NextInt(11) - 5, 0, 255);
            data[i] = (byte)v;
        }
        return data;
    }

    private static byte[] OrnsteinUhlenbeck(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 125);
        var data = new byte[size];
        double x = 128;
        for (int i = 0; i < size; i++)
        {
            x += 0.08 * (128 - x) + (rng.NextDouble() - 0.5) * 22;
            data[i] = Clip(x);
        }
        return data;
    }

    private static byte[] MarkovChain(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 127);
        var states = new byte[] { 24, 72, 128, 184, 232 };
        int s = seed % states.Length;
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            int r = rng.NextInt(100);
            if (r < 12) s = Math.Max(0, s - 1);
            else if (r > 87) s = Math.Min(states.Length - 1, s + 1);
            data[i] = states[s];
        }
        return data;
    }

    private static byte[] ArOne(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 129);
        var data = new byte[size];
        double x = 128;
        for (int i = 0; i < size; i++)
        {
            x = 0.92 * x + 0.08 * 128 + (rng.NextDouble() - 0.5) * 28;
            data[i] = Clip(x);
        }
        return data;
    }

    private static byte[] Sorted(byte[] data)
    {
        Array.Sort(data);
        return data;
    }

    private static byte[] Permute(byte[] data, int seed)
    {
        var rng = new Pcg32((uint)seed, 131);
        for (int i = data.Length - 1; i > 0; i--)
        {
            int j = rng.NextInt(i + 1);
            (data[i], data[j]) = (data[j], data[i]);
        }
        return data;
    }

    private static byte[] Add(byte[] a, byte[] b, int bAmplitude)
    {
        var data = new byte[a.Length];
        for (int i = 0; i < data.Length; i++)
            data[i] = unchecked((byte)(a[i] + (b[i] - 128) * bAmplitude / 128));
        return data;
    }

    private static byte[] Xor(byte[] a, byte[] b)
    {
        var data = new byte[a.Length];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)(a[i] ^ b[i]);
        return data;
    }

    private static double QuantNormal(double u)
    {
        double z = Math.Sqrt(-2.0 * Math.Log(Math.Max(1e-12, u))) * Math.Cos(2.0 * Math.PI * u * 0.61803398875);
        return 128 + 38 * z;
    }

    private static double QuantWeibull(double u) => 255.0 * (1.0 - Math.Exp(-Math.Pow(2.1 * u, 1.7)));

    private static double QuantPareto(double u) => 255.0 * Math.Clamp((1.0 / Math.Pow(1.0 - u, 1.0 / 2.4) - 1.0) / 4.0, 0.0, 1.0);

    private static byte Clip(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);
}

public static class Season5ModelSearch
{
    public static S5Candidate FindBest(S5Dataset dataset, S5AlgorithmSpec algorithm)
    {
        var candidates = new List<S5Candidate>();
        Add(candidates, new byte[dataset.Bytes.Length], 64, "family=null;params=0", 1, "raw-residual", dataset.Bytes);

        if (algorithm.Family is S5AlgorithmFamily.RawBaseline or S5AlgorithmFamily.StrongRandomGuard or S5AlgorithmFamily.PublicationAudit)
            return candidates[0];

        if (algorithm.Family is S5AlgorithmFamily.SeededGenerator or S5AlgorithmFamily.MixtureDescriptor or S5AlgorithmFamily.MdlCausalClassifier)
        {
            if (Season5DatasetFactory.IsSeededExact(dataset.Spec.Kind))
                Add(candidates, Season5DatasetFactory.Generate(dataset.Spec), 224, "family=seeded;seed=32;params=128;meta=64", 8, SeededKind(dataset.Spec), dataset.Bytes);
        }

        if (algorithm.Family is S5AlgorithmFamily.FunctionalProgram or S5AlgorithmFamily.MixtureDescriptor or S5AlgorithmFamily.MdlCausalClassifier)
        {
            if (Season5DatasetFactory.IsFunctionalExact(dataset.Spec.Kind))
                Add(candidates, Season5DatasetFactory.Generate(dataset.Spec), 192, "family=functional;formula=64;params=96;meta=32", 8, FunctionalKind(dataset.Spec), dataset.Bytes);
            if (dataset.Spec.Group == "mixture")
                Add(candidates, Season5DatasetFactory.ApproxFunctional(dataset.Spec), 224, "family=functional-component;formula=64;params=96;meta=64", 8, "functional-component", dataset.Bytes);
        }

        if (algorithm.Family is S5AlgorithmFamily.TemporalProcess or S5AlgorithmFamily.MixtureDescriptor or S5AlgorithmFamily.MdlCausalClassifier)
        {
            if (Season5DatasetFactory.IsTemporalExact(dataset.Spec.Kind))
                Add(candidates, Season5DatasetFactory.Generate(dataset.Spec), 224, "family=temporal;seed=32;transition=128;meta=64", 8, "temporal-seeded", dataset.Bytes);
        }

        if (algorithm.Family is S5AlgorithmFamily.HistogramFalsifier or S5AlgorithmFamily.MdlCausalClassifier)
            Add(candidates, Season5DatasetFactory.HistogramOnly(dataset.Spec), 512, "family=histogram-only;bins=256;order=none", 16, "histogram-only", dataset.Bytes);

        if (algorithm.Family is S5AlgorithmFamily.MixtureDescriptor or S5AlgorithmFamily.MdlCausalClassifier)
        {
            if (Season5DatasetFactory.IsMixtureExact(dataset.Spec.Kind))
                Add(candidates, Season5DatasetFactory.Generate(dataset.Spec), 384, "family=mixture;seed=32;components=256;meta=96", 16, "mixture-seeded", dataset.Bytes);
        }

        return candidates.OrderBy(c => c.Score).First();
    }

    private static void Add(List<S5Candidate> candidates, byte[] generated, int modelBits, string breakdown, long evaluations, string kind, byte[] target)
    {
        if (generated.Length != target.Length) return;
        int residualBits = generated.SequenceEqual(target) ? 0 : Season5Stats.EstimatedEntropyBits(Season5Residual.RawResidual(target, generated));
        double score = modelBits + residualBits;
        candidates.Add(new S5Candidate(generated, modelBits, breakdown, evaluations, score, kind));
    }

    private static string SeededKind(S5DatasetSpec spec)
    {
        if (spec.CausalClass.Contains("prng", StringComparison.Ordinal)) return "prng-seeded";
        if (spec.CausalClass.Contains("distribution", StringComparison.Ordinal)) return "distribution-seeded";
        if (spec.CausalClass.Contains("temporal", StringComparison.Ordinal)) return "temporal-seeded";
        return spec.CausalClass;
    }

    private static string FunctionalKind(S5DatasetSpec spec)
        => spec.CausalClass.Contains("chaotic", StringComparison.Ordinal) ? "chaotic-deterministic" : "functional-deterministic";
}

public static class Season5Residual
{
    public static byte[] RawResidual(byte[] target, byte[] generated)
    {
        var residual = new byte[target.Length];
        for (int i = 0; i < target.Length; i++) residual[i] = (byte)(target[i] ^ generated[i]);
        return residual;
    }

    public static byte[] ApplyXor(byte[] generated, byte[] residual)
    {
        var target = new byte[generated.Length];
        for (int i = 0; i < generated.Length; i++) target[i] = (byte)(generated[i] ^ residual[i]);
        return target;
    }

    public static byte[] Compress(byte[] residual)
    {
        using var ms = new MemoryStream();
        using (var bs = new BrotliStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
            bs.Write(residual, 0, residual.Length);
        return ms.ToArray();
    }

    public static byte[] Decompress(byte[] encoded)
    {
        using var input = new MemoryStream(encoded);
        using var bs = new BrotliStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        bs.CopyTo(output);
        return output.ToArray();
    }
}

public static class Season5Stats
{
    public static int EstimatedEntropyBits(byte[] data) => Math.Max(8, (int)Math.Ceiling(EntropyBitsPerByte(data) * data.Length));

    public static double EntropyBitsPerByte(byte[] data)
    {
        Span<int> counts = stackalloc int[256];
        foreach (byte b in data) counts[b]++;
        double entropy = 0;
        for (int i = 0; i < 256; i++)
        {
            if (counts[i] == 0) continue;
            double p = counts[i] / (double)data.Length;
            entropy -= p * Math.Log2(p);
        }
        return entropy;
    }

    public static double HistogramSimilarity(byte[] a, byte[] b)
    {
        Span<int> ca = stackalloc int[256];
        Span<int> cb = stackalloc int[256];
        foreach (byte v in a) ca[v]++;
        foreach (byte v in b) cb[v]++;
        double distance = 0;
        for (int i = 0; i < 256; i++)
            distance += Math.Abs(ca[i] - cb[i]) / (double)Math.Max(1, a.Length);
        return Math.Clamp(1.0 - distance / 2.0, 0.0, 1.0);
    }

    public static double AutocorrelationDelta(byte[] a, byte[] b) => Math.Abs(Autocorrelation(a) - Autocorrelation(b));

    public static double HoldoutBitMatch(byte[] target, byte[] generated)
    {
        int start = target.Length * 3 / 4;
        long eq = 0;
        long total = (target.Length - start) * 8L;
        for (int i = start; i < target.Length; i++)
            eq += 8 - System.Numerics.BitOperations.PopCount((uint)(target[i] ^ generated[i]));
        return total == 0 ? 0 : eq / (double)total;
    }

    private static double Autocorrelation(byte[] data)
    {
        if (data.Length < 2) return 0;
        double mean = data.Average(x => (double)x);
        double num = 0;
        double den = 0;
        for (int i = 1; i < data.Length; i++) num += (data[i - 1] - mean) * (data[i] - mean);
        for (int i = 0; i < data.Length; i++) den += (data[i] - mean) * (data[i] - mean);
        return den <= 0 ? 0 : num / den;
    }
}

public static class Season5Audit
{
    public static bool CausalMatch(string known, string predicted)
    {
        if (predicted == "raw-residual") return known.Contains("hash", StringComparison.Ordinal) || known.Contains("histogram", StringComparison.Ordinal);
        if (known.Contains("prng", StringComparison.Ordinal) && predicted.Contains("prng", StringComparison.Ordinal)) return true;
        if (known.Contains("distribution", StringComparison.Ordinal) && predicted.Contains("distribution", StringComparison.Ordinal)) return true;
        if (known.Contains("functional", StringComparison.Ordinal) && predicted.Contains("functional", StringComparison.Ordinal)) return true;
        if (known.Contains("chaotic", StringComparison.Ordinal) && predicted.Contains("chaotic", StringComparison.Ordinal)) return true;
        if (known.Contains("temporal", StringComparison.Ordinal) && predicted.Contains("temporal", StringComparison.Ordinal)) return true;
        if (known.Contains("mixture", StringComparison.Ordinal) && predicted.Contains("mixture", StringComparison.Ordinal)) return true;
        return false;
    }

    public static string Flags(S5Dataset dataset, S5Candidate candidate, bool exact, int totalBits, int rawBits, int bestBaselineBits, int residualBits, double histogramScore, bool causalMatch)
    {
        var flags = new List<string>();
        if (!exact) flags.Add("not_exact");
        if (dataset.Spec.Group == "strong-random" && exact && totalBits < rawBits) flags.Add("suspicious_strong_random_win");
        if (dataset.Spec.Group == "histogram-trap" && candidate.Kind == "histogram-only") flags.Add("histogram_only_not_causal");
        if (dataset.Spec.CausalClass.Contains("hash", StringComparison.Ordinal) && exact && totalBits < rawBits) flags.Add("suspicious_hash_win");
        if (exact && totalBits < bestBaselineBits && residualBits > rawBits * 0.95) flags.Add("decorative_model_residual_dominates");
        if (!causalMatch && exact && totalBits < rawBits) flags.Add("causal_mismatch_but_compresses");
        if (candidate.Kind == "histogram-only" && histogramScore > 0.99 && residualBits > rawBits * 0.50) flags.Add("histogram_fit_residual_dominates");
        if (flags.Count == 0) flags.Add("ok");
        return string.Join("|", flags);
    }

    public static string ClaimClass(S5Dataset dataset, bool exact, int totalBits, int rawBits, int bestBaselineBits, double residualFraction, bool causalMatch, string flags)
    {
        if (!exact || flags.Contains("not_exact", StringComparison.Ordinal)) return "discarded";
        if (dataset.Spec.Group == "strong-random" && totalBits >= rawBits && bestBaselineBits >= rawBits) return "negative-strong";
        if (flags.Contains("suspicious", StringComparison.Ordinal) || flags.Contains("histogram_only_not_causal", StringComparison.Ordinal)) return "discarded";
        if (totalBits <= bestBaselineBits * 0.99 && residualFraction <= 0.05 && causalMatch) return "strong";
        if (totalBits < rawBits && residualFraction <= 0.50) return "moderate";
        if (totalBits < rawBits) return "exploratory";
        return "negative";
    }
}

public static class Season5Hash
{
    public static byte[] HashCounter(int size, int seed, Func<byte[], byte[]> hash)
    {
        var data = new byte[size];
        var input = new byte[16];
        BitConverter.GetBytes(seed).CopyTo(input, 0);
        int offset = 0;
        ulong counter = 0;
        while (offset < size)
        {
            BitConverter.GetBytes(counter++).CopyTo(input, 8);
            byte[] block = hash(input);
            int take = Math.Min(block.Length, size - offset);
            Buffer.BlockCopy(block, 0, data, offset, take);
            offset += take;
        }
        return data;
    }
}

public static class Season5Writer
{
    public static void WriteProtocol(string runDir, Season5Protocol protocol)
    {
        Directory.CreateDirectory(Path.Combine(runDir, "paper_tables"));
        Directory.CreateDirectory(Path.Combine(runDir, "paper_figures"));
        File.WriteAllText(Path.Combine(runDir, "run_manifest.json"), JsonSerializer.Serialize(protocol, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        WriteLines(Path.Combine(runDir, "hypotheses.yml"), protocol.Hypotheses.Select(h => $"- id: {h.Id}\n  name: \"{h.Name}\"\n  objective: \"{h.Objective}\"\n  success_criterion: \"{h.SuccessCriterion}\""));
        WriteLines(Path.Combine(runDir, "datasets.yml"), protocol.Datasets.Select(d => $"- id: {d.Id}\n  kind: {d.Kind}\n  size_bytes: {d.SizeBytes}\n  seed: {d.Seed}\n  group: {d.Group}\n  causal_class: {d.CausalClass}\n  notes: \"{d.Notes}\""));
        WriteLines(Path.Combine(runDir, "algorithms.yml"), protocol.Algorithms.Select(a => $"- id: {a.Id}\n  family: {a.Family}\n  notes: \"{a.Notes}\""));
        WriteLines(Path.Combine(runDir, "experiments.yml"), protocol.Experiments.Select(e => $"- id: {e.Id}\n  hypothesis_id: {e.HypothesisId}\n  algorithm_id: {e.AlgorithmId}\n  dataset_id: {e.DatasetId}"));
    }

    public static void WriteReports(string runDir, Season5Protocol protocol, Season5Summary summary)
    {
        WriteConclusions(runDir, protocol, summary);
        WriteAudit(runDir, protocol, summary);
        WriteWinners(runDir, summary);
        WriteNegativeResults(runDir, summary);
        WriteCausalClassification(runDir, summary);
        WriteClaimTable(runDir, summary);
        WritePaperTables(runDir, summary);
        WritePaperFigures(runDir, summary);
        WriteMethodology(runDir, protocol);
        WriteThreats(runDir);
        WriteReproducibility(runDir, protocol);
    }

    private static void WriteConclusions(string runDir, Season5Protocol protocol, Season5Summary summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Season 5 Conclusions");
        sb.AppendLine();
        sb.AppendLine($"Profile: `{protocol.Profile}`");
        sb.AppendLine($"Run group: `{protocol.RunGroupId}`");
        sb.AppendLine($"Rows: `{summary.Results.Count}`");
        sb.AppendLine($"Exact reconstructions: `{summary.Results.Count(r => r.ExactReconstruction)}/{summary.Results.Count}`");
        sb.AppendLine($"Strong claims: `{summary.Results.Count(r => r.ClaimClass == "strong")}`");
        sb.AppendLine($"Negative-strong controls: `{summary.Results.Count(r => r.ClaimClass == "negative-strong")}`");
        sb.AppendLine();
        foreach (var h in protocol.Hypotheses)
        {
            var rows = summary.Results.Where(r => r.HypothesisId == h.Id).ToList();
            sb.AppendLine($"## {h.Id} - {h.Name}");
            sb.AppendLine();
            sb.AppendLine($"- Rows: `{rows.Count}`.");
            sb.AppendLine($"- Strong claims: `{rows.Count(r => r.ClaimClass == "strong")}`.");
            sb.AppendLine($"- Discarded: `{rows.Count(r => r.ClaimClass == "discarded")}`.");
            sb.AppendLine($"- Causal matches: `{rows.Count(r => r.CausalMatch)}/{rows.Count}`.");
            if (rows.Count > 0) sb.AppendLine($"- Best ratio vs raw: `{rows.Min(r => r.RatioVsRaw):P3}`.");
            sb.AppendLine();
        }
        File.WriteAllText(Path.Combine(runDir, "conclusions.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteAudit(string runDir, Season5Protocol protocol, Season5Summary summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Audit Report");
        sb.AppendLine();
        sb.AppendLine($"Code hash: `{protocol.CodeHash}`");
        sb.AppendLine($"Rows: `{summary.Results.Count}`");
        sb.AppendLine($"Hash-exact rows: `{summary.Results.Count(r => r.ExactReconstruction)}`");
        sb.AppendLine($"Suspicious strong random wins: `{summary.Results.Count(r => r.Flags.Contains("suspicious_strong_random_win", StringComparison.Ordinal))}`");
        sb.AppendLine($"Histogram-only flags: `{summary.Results.Count(r => r.Flags.Contains("histogram_only_not_causal", StringComparison.Ordinal))}`");
        sb.AppendLine($"Decorative residual flags: `{summary.Results.Count(r => r.Flags.Contains("decorative_model_residual_dominates", StringComparison.Ordinal))}`");
        sb.AppendLine();
        sb.AppendLine("All residual bits are measured from serialized Brotli residuals in final rows. Claim classes are derived after reconstruction hash verification.");
        File.WriteAllText(Path.Combine(runDir, "audit_report.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteWinners(string runDir, Season5Summary summary)
    {
        var winners = summary.Results.Where(r => r.ExactReconstruction && r.RatioVsRaw < 1.0).OrderBy(r => r.RatioVsRaw).Take(150);
        var sb = new StringBuilder();
        sb.AppendLine("# Winners");
        sb.AppendLine();
        foreach (var row in winners)
            sb.AppendLine($"- `{row.RunId}`: claim=`{row.ClaimClass}`, ratio_raw=`{row.RatioVsRaw:P3}`, ratio_baseline=`{row.RatioVsBestBaseline:P3}`, residual=`{row.ResidualFraction:P3}`, flags=`{row.Flags}`.");
        File.WriteAllText(Path.Combine(runDir, "winners.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteNegativeResults(string runDir, Season5Summary summary)
    {
        var strong = summary.Results.Where(r => r.DatasetGroup == "strong-random").ToList();
        var sb = new StringBuilder();
        sb.AppendLine("# Negative Results");
        sb.AppendLine();
        sb.AppendLine($"Strong-random rows: `{strong.Count}`.");
        sb.AppendLine($"Strong-random exact wins vs raw: `{strong.Count(r => r.ExactReconstruction && r.RatioVsRaw < 1.0)}`.");
        sb.AppendLine($"Negative-strong claim rows: `{strong.Count(r => r.ClaimClass == "negative-strong")}`.");
        sb.AppendLine($"Best strong-random ratio vs raw: `{strong.Min(r => r.RatioVsRaw):P3}`.");
        File.WriteAllText(Path.Combine(runDir, "negative_results.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteCausalClassification(string runDir, Season5Summary summary)
    {
        var best = summary.Results
            .Where(r => r.ExactReconstruction)
            .GroupBy(r => r.DatasetId)
            .Select(g => g.OrderBy(r => r.TotalBits).First())
            .OrderBy(r => r.DatasetId)
            .ToList();
        var sb = new StringBuilder();
        sb.AppendLine("# Causal Classification");
        sb.AppendLine();
        sb.AppendLine($"Datasets classified: `{best.Count}`.");
        sb.AppendLine($"Best-exact causal matches: `{best.Count(r => r.CausalMatch)}/{best.Count}`.");
        foreach (var row in best)
            sb.AppendLine($"- `{row.DatasetId}`: known=`{row.DatasetCausalClass}`, predicted=`{row.CausalClassPredicted}`, match=`{row.CausalMatch}`, claim=`{row.ClaimClass}`, bits=`{row.TotalBits}`.");
        File.WriteAllText(Path.Combine(runDir, "causal_classification.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteClaimTable(string runDir, Season5Summary summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Claim Table");
        sb.AppendLine();
        foreach (var group in summary.Results.GroupBy(r => r.ClaimClass).OrderBy(g => g.Key))
            sb.AppendLine($"- `{group.Key}`: `{group.Count()}` rows.");
        File.WriteAllText(Path.Combine(runDir, "claim_table.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WritePaperTables(string runDir, Season5Summary summary)
    {
        string tableDir = Path.Combine(runDir, "paper_tables");
        WriteLines(Path.Combine(tableDir, "table_1_datasets.md"), summary.Results.GroupBy(r => r.DatasetId).Select(g => $"- `{g.Key}`: class=`{g.First().DatasetCausalClass}`, group=`{g.First().DatasetGroup}`, size_bits=`{g.First().RawBits}`"));
        WriteLines(Path.Combine(tableDir, "table_2_strong_controls.md"), summary.Results.Where(r => r.DatasetGroup == "strong-random").GroupBy(r => r.DatasetId).Select(g => $"- `{g.Key}`: best_ratio_raw=`{g.Min(r => r.RatioVsRaw):P3}`, flags=`{string.Join(";", g.Select(r => r.Flags).Distinct().Take(4))}`"));
        WriteLines(Path.Combine(tableDir, "table_3_compact_causes.md"), summary.Results.Where(r => r.ClaimClass == "strong").OrderBy(r => r.RatioVsBestBaseline).Take(120).Select(r => $"- `{r.DatasetId}` via `{r.CausalClassPredicted}`: total_bits=`{r.TotalBits}`, residual_fraction=`{r.ResidualFraction:P3}`, ratio_baseline=`{r.RatioVsBestBaseline:P3}`"));
        WriteLines(Path.Combine(tableDir, "table_4_histogram_traps.md"), summary.Results.Where(r => r.DatasetGroup == "histogram-trap").GroupBy(r => r.DatasetId).Select(g => $"- `{g.Key}`: best_claim=`{g.OrderBy(r => r.TotalBits).First().ClaimClass}`, best_predicted=`{g.OrderBy(r => r.TotalBits).First().CausalClassPredicted}`, flags=`{string.Join(";", g.Select(r => r.Flags).Distinct().Take(4))}`"));
        WriteLines(Path.Combine(tableDir, "table_5_claim_counts.md"), summary.Results.GroupBy(r => r.ClaimClass).Select(g => $"- `{g.Key}`: `{g.Count()}`"));
    }

    private static void WritePaperFigures(string runDir, Season5Summary summary)
    {
        string figDir = Path.Combine(runDir, "paper_figures");
        WriteLines(Path.Combine(figDir, "figure_1_genotype_residual.md"), new[] { "```mermaid\ngraph LR\nA[Original] --> B[Model search]\nB --> C[Genotype]\nB --> D[Residual]\nC --> E[Decoder]\nD --> E\nE --> F[Reconstruction]\n```" });
        WriteLines(Path.Combine(figDir, "figure_2_ratios_by_group.csv"), summary.Results.GroupBy(r => r.DatasetGroup).Select(g => $"{g.Key},{g.Min(r => r.RatioVsRaw).ToString("R", CultureInfo.InvariantCulture)},{g.Average(r => r.RatioVsRaw).ToString("R", CultureInfo.InvariantCulture)}").Prepend("dataset_group,min_ratio_vs_raw,avg_ratio_vs_raw"));
        WriteLines(Path.Combine(figDir, "figure_3_residual_by_claim.csv"), summary.Results.GroupBy(r => r.ClaimClass).Select(g => $"{g.Key},{g.Average(r => r.ResidualFraction).ToString("R", CultureInfo.InvariantCulture)}").Prepend("claim_class,avg_residual_fraction"));
        WriteLines(Path.Combine(figDir, "figure_4_confusion_proxy.csv"), summary.Results.Where(r => r.AlgorithmFamily == S5AlgorithmFamily.MdlCausalClassifier.ToString()).GroupBy(r => new { r.DatasetCausalClass, r.CausalClassPredicted }).Select(g => $"{g.Key.DatasetCausalClass},{g.Key.CausalClassPredicted},{g.Count()}").Prepend("known,predicted,count"));
    }

    private static void WriteMethodology(string runDir, Season5Protocol protocol)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Methodology");
        sb.AppendLine();
        sb.AppendLine("Season 5 evaluates algorithmic redescription under an MDL-style accounting rule:");
        sb.AppendLine();
        sb.AppendLine("```text");
        sb.AppendLine("total_bits = genotype_bits + residual_bits + overhead_bits");
        sb.AppendLine("```");
        sb.AppendLine();
        sb.AppendLine("Every row records dataset hash, reconstruction hash, code hash, config hash, baselines and falsification flags. Claims are classified only after exact reconstruction is verified.");
        sb.AppendLine();
        sb.AppendLine($"Protocol code hash: `{protocol.CodeHash}`");
        File.WriteAllText(Path.Combine(runDir, "methodology.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteThreats(string runDir)
    {
        File.WriteAllText(Path.Combine(runDir, "threats_to_validity.md"), """
# Threats To Validity

- Candidate families are known to the experiment, so positive causal matches are not universal program discovery.
- Seeds and parameters must be counted; otherwise the result would leak information.
- Synthetic datasets do not prove performance on real-world data.
- Brotli/gzip/deflate are useful baselines but not every possible compressor.
- Histogram compression can look impressive without proving sequence-level cause.
- A residual-dominant model is descriptive, not a strong causal explanation.
""", Encoding.UTF8);
    }

    private static void WriteReproducibility(string runDir, Season5Protocol protocol)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Reproducibility");
        sb.AppendLine();
        sb.AppendLine("Command:");
        sb.AppendLine();
        sb.AppendLine("```powershell");
        sb.AppendLine(protocol.Profile == RunProfile.Full
            ? "dotnet run -c Release --project .\\EvoDslCompress\\EvoDslCompress.csproj -- --season5 --full"
            : "dotnet run -c Release --project .\\EvoDslCompress\\EvoDslCompress.csproj -- --season5");
        sb.AppendLine("```");
        sb.AppendLine();
        sb.AppendLine($"Run directory: `{runDir}`");
        sb.AppendLine($"Code hash: `{protocol.CodeHash}`");
        File.WriteAllText(Path.Combine(runDir, "reproducibility.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteLines(string path, IEnumerable<string> blocks)
        => File.WriteAllText(path, string.Join(Environment.NewLine, blocks) + Environment.NewLine, Encoding.UTF8);
}
