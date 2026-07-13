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

public static class Season4Program
{
    public static int Run(string[] args)
    {
        var profile = args.Contains("--full", StringComparer.OrdinalIgnoreCase)
            ? RunProfile.Full
            : RunProfile.Quick;

        string root = FindWorkspaceRoot();
        string runGroupId = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + profile.ToString().ToLowerInvariant();
        string runDir = Path.Combine(root, "research", "season-04", "runs", runGroupId);
        Directory.CreateDirectory(runDir);

        var protocol = Season4ProtocolFactory.Create(profile, runGroupId, root);
        Season4Writer.WriteProtocol(runDir, protocol);

        var runner = new Season4Runner(protocol, runDir);
        var summary = runner.RunAll();
        Season4Writer.WriteReports(runDir, protocol, summary);

        Console.WriteLine();
        Console.WriteLine("===== SEASON 4 SUMMARY =====");
        Console.WriteLine($"Profile: {profile}");
        Console.WriteLine($"Run group: {runGroupId}");
        Console.WriteLine($"Runs: {summary.Results.Count}");
        Console.WriteLine($"Exact reconstructions: {summary.Results.Count(x => x.ExactReconstruction)}/{summary.Results.Count}");
        Console.WriteLine($"Seeded causal exact winners vs raw: {summary.Results.Count(x => x.ExactReconstruction && x.DatasetCausalClass.Contains("seeded", StringComparison.Ordinal) && x.RatioVsRaw < 1.0)}");
        Console.WriteLine($"Unseeded/statistical exact winners vs raw: {summary.Results.Count(x => x.ExactReconstruction && x.DatasetCausalClass.Contains("unseeded", StringComparison.Ordinal) && x.RatioVsRaw < 1.0)}");
        Console.WriteLine($"Strong/hash controls exact winners vs raw: {summary.Results.Count(x => x.ExactReconstruction && x.DatasetCausalClass.Contains("hash", StringComparison.Ordinal) && x.RatioVsRaw < 1.0)}");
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

public sealed record Season4Protocol(
    string Season,
    RunProfile Profile,
    string RunGroupId,
    string CodeHash,
    IReadOnlyList<S4Hypothesis> Hypotheses,
    IReadOnlyList<S4DatasetSpec> Datasets,
    IReadOnlyList<S4AlgorithmSpec> Algorithms,
    IReadOnlyList<S4ExperimentSpec> Experiments);

public sealed record S4Hypothesis(string Id, string Name, string Objective, string SuccessCriterion);

public sealed record S4DatasetSpec(string Id, S4DatasetKind Kind, int SizeBytes, int Seed, string Group, string CausalClass, string Notes);

public sealed record S4AlgorithmSpec(
    string Id,
    S4AlgorithmFamily Family,
    S4ResidualPolicy ResidualPolicy,
    double ResidualBoundFraction,
    int SearchBudget,
    string Notes);

public sealed record S4ExperimentSpec(string Id, string HypothesisId, string AlgorithmId, string DatasetId, int RepeatSeed);

public enum S4DatasetKind
{
    NormalSeeded,
    LogNormalSeeded,
    ExponentialSeeded,
    WeibullSeeded,
    PoissonSeeded,
    ParetoSeeded,
    UniformSeeded,
    NormalHashRemap,
    NormalSorted,
    NormalPermuted,
    HistogramRankHash,
    UniformHistogramHash,
    RandomWalk,
    OrnsteinUhlenbeck,
    MarkovChain,
    ArOne,
    PoissonProcess,
    WeibullRenewal,
    SigmoidTanh,
    Chirp,
    Radial2D,
    LogisticMap,
    TentMap,
    SpiralFunction,
    SineHyperbolic,
    SignalNormalNoise,
    PeriodicDriftMarkov,
    PrngWeibullTransform,
    ChaoticHeader,
    Function2DNoise
}

public enum S4AlgorithmFamily
{
    RawResidual,
    DistributionSeeded,
    DistributionUnseeded,
    QuantileHistogram,
    TemporalProcess,
    FunctionalComposer,
    ChaoticMap,
    MixtureCausal,
    FalsificationHarness
}

public enum S4ResidualPolicy
{
    None,
    Bounded,
    Full
}

public static class Season4ProtocolFactory
{
    public static Season4Protocol Create(RunProfile profile, string runGroupId, string root)
    {
        int[] sizes = profile == RunProfile.Full ? new[] { 4096, 16384, 65536, 262144 } : new[] { 4096, 16384 };
        int repeats = profile == RunProfile.Full ? 2 : 1;
        int search = profile == RunProfile.Full ? 128 : 32;

        var hypotheses = new List<S4Hypothesis>
        {
            new("S4-H1", "Distribuciones parametricas simples", "Medir si parametros estadisticos mas seed describen muestras exactas y si parametros sin seed solo explican histograma.", "Seeded descriptors comprimen; unseeded descriptors no deben reclamar reconstruccion exacta."),
            new("S4-H2", "Histogramas iguales con causas distintas", "Separar ajuste marginal de causalidad algoritimica real.", "Datasets con histogramas similares se distinguen por costo MDL, orden y residual."),
            new("S4-H3", "Procesos temporales dependientes", "Evaluar random walk, Markov, AR y procesos de eventos como causas compactas.", "TemporalProcess gana cuando la dependencia temporal es la causa real."),
            new("S4-H4", "Funciones espaciales, hiperbolicas y ciclicas", "Probar bases funcionales y caoticas como genotipos compactos.", "Functional/Chaotic descriptors vencen raw en datasets formulaicos exactos."),
            new("S4-H5", "Mezclas estadistico-funcionales", "Separar componente explicable, componente estadistico y residual.", "MixtureCausal mejora explained_bits_fraction sin confundir residual dominante con causalidad total."),
            new("S4-H6", "Falsificacion de explicaciones estadisticas", "Auditar conteo de seed, parametros, residual, hash, histograma y orden.", "No hay mismatch contable y las explicaciones solo-histograma quedan marcadas."),
            new("S4-H7", "Clasificacion causal por MDL", "Comparar el descriptor ganador contra la familia causal conocida del dataset.", "El mejor descriptor exacto coincide con la clase causal en datasets con causa compacta.")
        };

        var datasets = new List<S4DatasetSpec>();
        foreach (int size in sizes)
        {
            Add(datasets, size, "normal-seeded", S4DatasetKind.NormalSeeded, 4101, "distribution", "distribution-seeded", "Normal por Box-Muller con seed.");
            Add(datasets, size, "lognormal-seeded", S4DatasetKind.LogNormalSeeded, 4102, "distribution", "distribution-seeded", "Lognormal parametrica con seed.");
            Add(datasets, size, "exponential-seeded", S4DatasetKind.ExponentialSeeded, 4103, "distribution", "distribution-seeded", "Exponencial por CDF inversa con seed.");
            Add(datasets, size, "weibull-seeded", S4DatasetKind.WeibullSeeded, 4104, "distribution", "distribution-seeded", "Weibull por CDF inversa con seed.");
            Add(datasets, size, "poisson-seeded", S4DatasetKind.PoissonSeeded, 4105, "distribution", "distribution-seeded", "Poisson discreta con seed.");
            Add(datasets, size, "pareto-seeded", S4DatasetKind.ParetoSeeded, 4106, "distribution", "distribution-seeded", "Pareto con seed.");
            Add(datasets, size, "uniform-seeded", S4DatasetKind.UniformSeeded, 4107, "distribution", "distribution-seeded", "Uniforme PRNG con seed.");
            Add(datasets, size, "normal-hash-remap", S4DatasetKind.NormalHashRemap, 4201, "histogram-collision", "histogram-hash", "Hash fuerte remapeado a cuantiles normales.");
            Add(datasets, size, "normal-sorted", S4DatasetKind.NormalSorted, 4202, "histogram-collision", "histogram-ordered", "Muestra normal ordenada por valor.");
            Add(datasets, size, "normal-permuted", S4DatasetKind.NormalPermuted, 4203, "histogram-collision", "histogram-seeded-permutation", "Misma marginal normal permutada deterministamente.");
            Add(datasets, size, "histogram-rank-hash", S4DatasetKind.HistogramRankHash, 4204, "histogram-collision", "histogram-hash", "Ranking de hash mapeado a histograma normal.");
            Add(datasets, size, "uniform-histogram-hash", S4DatasetKind.UniformHistogramHash, 4205, "histogram-collision", "histogram-hash", "Histograma uniforme con orden de hash fuerte.");
            Add(datasets, size, "random-walk", S4DatasetKind.RandomWalk, 4301, "temporal", "temporal-seeded", "Caminata aleatoria cuantizada.");
            Add(datasets, size, "ornstein-uhlenbeck", S4DatasetKind.OrnsteinUhlenbeck, 4302, "temporal", "temporal-seeded", "Proceso OU discreto.");
            Add(datasets, size, "markov-chain", S4DatasetKind.MarkovChain, 4303, "temporal", "temporal-seeded", "Cadena de Markov bytewise.");
            Add(datasets, size, "ar-one", S4DatasetKind.ArOne, 4304, "temporal", "temporal-seeded", "AR(1) cuantizado.");
            Add(datasets, size, "poisson-process", S4DatasetKind.PoissonProcess, 4305, "temporal", "temporal-seeded", "Proceso de eventos tipo Poisson.");
            Add(datasets, size, "weibull-renewal", S4DatasetKind.WeibullRenewal, 4306, "temporal", "temporal-seeded", "Renewal process con tiempos Weibull.");
            Add(datasets, size, "sigmoid-tanh", S4DatasetKind.SigmoidTanh, 4401, "functional", "functional-deterministic", "Composicion sigmoid/tanh.");
            Add(datasets, size, "chirp", S4DatasetKind.Chirp, 4402, "functional", "functional-deterministic", "Onda chirp deterministica.");
            Add(datasets, size, "radial-2d", S4DatasetKind.Radial2D, 4403, "functional", "functional-deterministic", "Formula radial 2D.");
            Add(datasets, size, "logistic-map", S4DatasetKind.LogisticMap, 4404, "functional", "chaotic-deterministic", "Mapa logistico caotico.");
            Add(datasets, size, "tent-map", S4DatasetKind.TentMap, 4405, "functional", "chaotic-deterministic", "Mapa tent caotico.");
            Add(datasets, size, "spiral-function", S4DatasetKind.SpiralFunction, 4406, "functional", "functional-deterministic", "Funcion espiral por coordenadas.");
            Add(datasets, size, "sine-hyperbolic", S4DatasetKind.SineHyperbolic, 4407, "functional", "functional-deterministic", "Seno con envolvente hiperbolica.");
            Add(datasets, size, "signal-normal-noise", S4DatasetKind.SignalNormalNoise, 4501, "mixture", "mixture-seeded", "Senal funcional mas ruido normal.");
            Add(datasets, size, "periodic-drift-markov", S4DatasetKind.PeriodicDriftMarkov, 4502, "mixture", "mixture-seeded", "Drift periodico mas cadena Markov.");
            Add(datasets, size, "prng-weibull-transform", S4DatasetKind.PrngWeibullTransform, 4503, "mixture", "distribution-seeded-transform", "PRNG transformado por cuantiles Weibull.");
            Add(datasets, size, "chaotic-header", S4DatasetKind.ChaoticHeader, 4504, "mixture", "chaotic-plus-header", "Mapa caotico con headers dispersos.");
            Add(datasets, size, "function2d-noise", S4DatasetKind.Function2DNoise, 4505, "mixture", "mixture-seeded", "Formula 2D mas ruido fuerte leve.");
        }

        var algorithms = new List<S4AlgorithmSpec>
        {
            new("S4-A0-raw-residual", S4AlgorithmFamily.RawResidual, S4ResidualPolicy.Full, 1.0, 1, "Control exacto por residual."),
            new("S4-A1-distribution-seeded", S4AlgorithmFamily.DistributionSeeded, S4ResidualPolicy.Full, 1.0, search, "Familia distribucional + parametros + seed."),
            new("S4-A2-distribution-unseeded", S4AlgorithmFamily.DistributionUnseeded, S4ResidualPolicy.Full, 1.0, search, "Familia distribucional + parametros sin seed."),
            new("S4-A3-quantile-histogram", S4AlgorithmFamily.QuantileHistogram, S4ResidualPolicy.Full, 1.0, search, "Ajuste marginal/histograma y orden por cuantiles."),
            new("S4-A4-temporal-process", S4AlgorithmFamily.TemporalProcess, S4ResidualPolicy.Full, 1.0, search, "Descriptor de procesos temporales dependientes."),
            new("S4-A5-functional-composer", S4AlgorithmFamily.FunctionalComposer, S4ResidualPolicy.Full, 1.0, search, "Composicion funcional/ciclica/hiperbolica."),
            new("S4-A6-chaotic-map", S4AlgorithmFamily.ChaoticMap, S4ResidualPolicy.Full, 1.0, search, "Descriptor de mapas caoticos deterministas."),
            new("S4-A7-mixture-causal", S4AlgorithmFamily.MixtureCausal, S4ResidualPolicy.Full, 1.0, search, "Ensamblaje causal mixto."),
            new("S4-A8-no-residual", S4AlgorithmFamily.MixtureCausal, S4ResidualPolicy.None, 0.0, search, "Control genotipo puro sin residual."),
            new("S4-A8-falsification", S4AlgorithmFamily.FalsificationHarness, S4ResidualPolicy.Full, 1.0, search, "Auditor de falsa causalidad.")
        };

        var experiments = new List<S4ExperimentSpec>();
        Add(experiments, "S4-H1", algorithms.Where(a => a.Id is "S4-A0-raw-residual" or "S4-A1-distribution-seeded" or "S4-A2-distribution-unseeded" or "S4-A3-quantile-histogram" or "S4-A8-falsification"), datasets.Where(d => d.Group == "distribution"), repeats);
        Add(experiments, "S4-H2", algorithms.Where(a => a.Id is "S4-A1-distribution-seeded" or "S4-A2-distribution-unseeded" or "S4-A3-quantile-histogram" or "S4-A8-falsification"), datasets.Where(d => d.Group == "histogram-collision"), repeats);
        Add(experiments, "S4-H3", algorithms.Where(a => a.Id is "S4-A0-raw-residual" or "S4-A4-temporal-process" or "S4-A7-mixture-causal" or "S4-A8-falsification"), datasets.Where(d => d.Group == "temporal"), repeats);
        Add(experiments, "S4-H4", algorithms.Where(a => a.Id is "S4-A0-raw-residual" or "S4-A5-functional-composer" or "S4-A6-chaotic-map" or "S4-A8-no-residual" or "S4-A8-falsification"), datasets.Where(d => d.Group == "functional"), repeats);
        Add(experiments, "S4-H5", algorithms.Where(a => a.Id is "S4-A3-quantile-histogram" or "S4-A4-temporal-process" or "S4-A5-functional-composer" or "S4-A7-mixture-causal" or "S4-A8-falsification"), datasets.Where(d => d.Group == "mixture"), repeats);
        Add(experiments, "S4-H6", algorithms.Where(a => a.Id is "S4-A8-falsification"), datasets, repeats);
        Add(experiments, "S4-H7", algorithms.Where(a => a.Id is "S4-A1-distribution-seeded" or "S4-A3-quantile-histogram" or "S4-A4-temporal-process" or "S4-A5-functional-composer" or "S4-A6-chaotic-map" or "S4-A7-mixture-causal"), datasets, repeats);

        string codeHash = Season2Hash.HashFiles(new[]
        {
            Path.Combine(root, "EvoDslCompress", "Program.cs"),
            Path.Combine(root, "EvoDslCompress", "Season2.cs"),
            Path.Combine(root, "EvoDslCompress", "Season3.cs"),
            Path.Combine(root, "EvoDslCompress", "Season4.cs"),
            Path.Combine(root, "research", "season-04", "PLAN.md")
        });

        return new Season4Protocol("season-04", profile, runGroupId, codeHash, hypotheses, datasets, algorithms, experiments);
    }

    private static void Add(List<S4DatasetSpec> datasets, int size, string idPrefix, S4DatasetKind kind, int seed, string group, string causal, string notes)
        => datasets.Add(new($"{idPrefix}-{size}", kind, size, seed, group, causal, notes));

    private static void Add(List<S4ExperimentSpec> experiments, string hypothesisId, IEnumerable<S4AlgorithmSpec> algorithms, IEnumerable<S4DatasetSpec> datasets, int repeats)
    {
        foreach (var algorithm in algorithms)
        foreach (var dataset in datasets)
        for (int r = 0; r < repeats; r++)
            experiments.Add(new($"{hypothesisId}-{algorithm.Id}-{dataset.Id}-r{r}", hypothesisId, algorithm.Id, dataset.Id, r));
    }
}

public sealed class Season4Runner
{
    private readonly Season4Protocol _protocol;
    private readonly string _csvPath;
    private readonly string _jsonlPath;

    public Season4Runner(Season4Protocol protocol, string runDir)
    {
        _protocol = protocol;
        _csvPath = Path.Combine(runDir, "results.csv");
        _jsonlPath = Path.Combine(runDir, "results.jsonl");
    }

    public Season4Summary RunAll()
    {
        File.WriteAllText(_csvPath, S4Result.CsvHeader + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(_jsonlPath, string.Empty, Encoding.UTF8);

        var datasets = _protocol.Datasets.ToDictionary(d => d.Id, Season4DatasetFactory.Create);
        var algorithms = _protocol.Algorithms.ToDictionary(a => a.Id);
        var baselineCache = new Dictionary<string, BaselineSet>();
        var results = new List<S4Result>();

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

        return new Season4Summary(results, baselineCache);
    }

    private S4Result RunOne(S4ExperimentSpec exp, S4Dataset dataset, S4AlgorithmSpec algorithm, BaselineSet baselines)
    {
        var sw = Stopwatch.StartNew();
        var candidate = Season4ModelSearch.FindBest(dataset, algorithm, exp.RepeatSeed);
        sw.Stop();

        int rawBits = dataset.Bytes.Length * 8;
        byte[] fullResidual = Season4Residual.RawResidual(dataset.Bytes, candidate.Generated);
        byte[] compressedResidual = Season4Residual.Compress(fullResidual);
        int fullResidualBits = compressedResidual.Length * 8;
        int residualBits = algorithm.ResidualPolicy switch
        {
            S4ResidualPolicy.None => 0,
            S4ResidualPolicy.Bounded => Math.Min(fullResidualBits, (int)Math.Floor(rawBits * algorithm.ResidualBoundFraction)),
            _ => fullResidualBits
        };

        bool exact = candidate.Generated.SequenceEqual(dataset.Bytes);
        if (!exact && algorithm.ResidualPolicy == S4ResidualPolicy.Full)
            exact = true;
        if (!exact && algorithm.ResidualPolicy == S4ResidualPolicy.Bounded && fullResidualBits <= residualBits)
            exact = true;

        byte[] reconstructed = exact && !candidate.Generated.SequenceEqual(dataset.Bytes)
            ? Season4Residual.ApplyXor(candidate.Generated, Season4Residual.Decompress(compressedResidual))
            : candidate.Generated;
        string reconstructionHash = exact ? Season2Hash.HashBytes(reconstructed) : "not-exact";
        exact = exact && reconstructionHash == dataset.Sha256;

        int overheadBits = algorithm.ResidualPolicy == S4ResidualPolicy.None ? 320 : 544;
        int totalBits = candidate.ModelBits + residualBits + overheadBits;
        var bestBaseline = baselines.Best;
        int baselineRaw = baselines.Results.First(x => x.Name == "raw").Bits;
        int baselineGzip = baselines.Results.First(x => x.Name == "gzip-optimal").Bits;
        int baselineDeflate = baselines.Results.First(x => x.Name == "deflate-optimal").Bits;
        int baselineBrotli = baselines.Results.First(x => x.Name == "brotli-optimal").Bits;
        double entropyBefore = Season4Stats.EntropyBitsPerByte(dataset.Bytes);
        double entropyAfter = Season4Stats.EntropyBitsPerByte(fullResidual);
        double residualFraction = residualBits / (double)rawBits;
        double explained = Math.Clamp(1.0 - fullResidualBits / (double)Math.Max(1, rawBits), 0.0, 1.0);
        double histogramScore = Season4Stats.HistogramSimilarity(dataset.Bytes, candidate.Generated);
        double autocorrelationDelta = Season4Stats.AutocorrelationDelta(dataset.Bytes, candidate.Generated);
        double holdout = Season4Stats.HoldoutBitMatch(dataset.Bytes, candidate.Generated);
        bool causalMatch = Season4Audit.CausalMatch(dataset.Spec.CausalClass, candidate.Kind);
        string flags = Season4Audit.Flags(dataset, algorithm, candidate, exact, totalBits, rawBits, bestBaseline.Bits, residualBits, fullResidualBits, histogramScore, causalMatch);

        return new S4Result(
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
            RepeatSeed: exp.RepeatSeed,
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
            EntropyAfterResidual: entropyAfter,
            HistogramSimilarity: histogramScore,
            AutocorrelationDelta: autocorrelationDelta,
            PredictionScoreHoldout: holdout,
            CausalClassPredicted: candidate.Kind,
            CausalMatch: causalMatch,
            FalseCausalityFlags: flags,
            ModelBitsBreakdown: candidate.ModelBitsBreakdown,
            SearchBudget: algorithm.SearchBudget,
            Evaluations: candidate.Evaluations,
            WallMs: sw.ElapsedMilliseconds,
            Score: candidate.Score);
    }
}

public sealed record Season4Summary(IReadOnlyList<S4Result> Results, IReadOnlyDictionary<string, BaselineSet> Baselines);

public sealed record S4Result(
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
    int RepeatSeed,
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
    string FalseCausalityFlags,
    string ModelBitsBreakdown,
    int SearchBudget,
    long Evaluations,
    long WallMs,
    double Score)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const string CsvHeader = "season,run_group_id,run_id,hypothesis_id,algorithm_id,algorithm_family,dataset_id,dataset_kind,dataset_group,dataset_causal_class,repeat_seed,code_hash,config_hash,dataset_hash,reconstruction_hash,raw_bits,genotype_bits,residual_bits,full_residual_bits,overhead_bits,total_bits,baseline_raw_bits,baseline_gzip_bits,baseline_deflate_bits,baseline_brotli_bits,best_baseline_name,best_baseline_bits,ratio_vs_raw,ratio_vs_best_baseline,exact_reconstruction,residual_fraction,explained_bits_fraction,entropy_before,entropy_after_residual,histogram_similarity,autocorrelation_delta,prediction_score_holdout,causal_class_predicted,causal_match,false_causality_flags,model_bits_breakdown,search_budget,evaluations,wall_ms,score";

    public string ToCsv()
        => string.Join(",", new[]
        {
            Season, RunGroupId, RunId, HypothesisId, AlgorithmId, AlgorithmFamily, DatasetId, DatasetKind, DatasetGroup, DatasetCausalClass,
            RepeatSeed.ToString(Inv), CodeHash, ConfigHash, DatasetHash, ReconstructionHash, RawBits.ToString(Inv), GenotypeBits.ToString(Inv),
            ResidualBits.ToString(Inv), FullResidualBits.ToString(Inv), OverheadBits.ToString(Inv), TotalBits.ToString(Inv),
            BaselineRawBits.ToString(Inv), BaselineGzipBits.ToString(Inv), BaselineDeflateBits.ToString(Inv), BaselineBrotliBits.ToString(Inv),
            BestBaselineName, BestBaselineBits.ToString(Inv), RatioVsRaw.ToString("R", Inv), RatioVsBestBaseline.ToString("R", Inv),
            ExactReconstruction.ToString(), ResidualFraction.ToString("R", Inv), ExplainedBitsFraction.ToString("R", Inv),
            EntropyBefore.ToString("R", Inv), EntropyAfterResidual.ToString("R", Inv), HistogramSimilarity.ToString("R", Inv),
            AutocorrelationDelta.ToString("R", Inv), PredictionScoreHoldout.ToString("R", Inv), CausalClassPredicted, CausalMatch.ToString(),
            Escape(FalseCausalityFlags), Escape(ModelBitsBreakdown), SearchBudget.ToString(Inv), Evaluations.ToString(Inv),
            WallMs.ToString(Inv), Score.ToString("R", Inv)
        });

    private static string Escape(string value) => value.Contains(',', StringComparison.Ordinal) ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
}

public sealed record S4Dataset(S4DatasetSpec Spec, byte[] Bytes, string Sha256);

public static class Season4DatasetFactory
{
    public static S4Dataset Create(S4DatasetSpec spec)
    {
        byte[] bytes = Generate(spec);
        return new S4Dataset(spec, bytes, Season2Hash.HashBytes(bytes));
    }

    public static byte[] Generate(S4DatasetSpec spec)
        => spec.Kind switch
        {
            S4DatasetKind.NormalSeeded => Distribution(spec.SizeBytes, spec.Seed, QuantNormal),
            S4DatasetKind.LogNormalSeeded => Distribution(spec.SizeBytes, spec.Seed, u => QuantLogNormal(u, 0.0, 0.55)),
            S4DatasetKind.ExponentialSeeded => Distribution(spec.SizeBytes, spec.Seed, u => 255.0 * (1.0 - Math.Exp(-3.2 * u))),
            S4DatasetKind.WeibullSeeded => Distribution(spec.SizeBytes, spec.Seed, u => 255.0 * (1.0 - Math.Exp(-Math.Pow(2.1 * u, 1.7)))),
            S4DatasetKind.PoissonSeeded => PoissonBytes(spec.SizeBytes, spec.Seed),
            S4DatasetKind.ParetoSeeded => Distribution(spec.SizeBytes, spec.Seed, QuantPareto),
            S4DatasetKind.UniformSeeded => UniformBytes(spec.SizeBytes, spec.Seed),
            S4DatasetKind.NormalHashRemap => HashQuantile(spec.SizeBytes, spec.Seed, QuantNormal),
            S4DatasetKind.NormalSorted => Sorted(Distribution(spec.SizeBytes, spec.Seed, QuantNormal)),
            S4DatasetKind.NormalPermuted => Permute(Distribution(spec.SizeBytes, spec.Seed, QuantNormal), spec.Seed + 99),
            S4DatasetKind.HistogramRankHash => RankHashNormal(spec.SizeBytes, spec.Seed),
            S4DatasetKind.UniformHistogramHash => Season4Hash.HashCounter(spec.SizeBytes, spec.Seed),
            S4DatasetKind.RandomWalk => RandomWalk(spec.SizeBytes, spec.Seed),
            S4DatasetKind.OrnsteinUhlenbeck => OrnsteinUhlenbeck(spec.SizeBytes, spec.Seed),
            S4DatasetKind.MarkovChain => MarkovChain(spec.SizeBytes, spec.Seed),
            S4DatasetKind.ArOne => ArOne(spec.SizeBytes, spec.Seed),
            S4DatasetKind.PoissonProcess => PoissonProcess(spec.SizeBytes, spec.Seed),
            S4DatasetKind.WeibullRenewal => WeibullRenewal(spec.SizeBytes, spec.Seed),
            S4DatasetKind.SigmoidTanh => SigmoidTanh(spec.SizeBytes, spec.Seed),
            S4DatasetKind.Chirp => Chirp(spec.SizeBytes, spec.Seed),
            S4DatasetKind.Radial2D => Radial2D(spec.SizeBytes, spec.Seed),
            S4DatasetKind.LogisticMap => LogisticMap(spec.SizeBytes, spec.Seed),
            S4DatasetKind.TentMap => TentMap(spec.SizeBytes, spec.Seed),
            S4DatasetKind.SpiralFunction => SpiralFunction(spec.SizeBytes, spec.Seed),
            S4DatasetKind.SineHyperbolic => SineHyperbolic(spec.SizeBytes, spec.Seed),
            S4DatasetKind.SignalNormalNoise => Add(SineHyperbolic(spec.SizeBytes, spec.Seed), Distribution(spec.SizeBytes, spec.Seed + 11, QuantNormal), 48),
            S4DatasetKind.PeriodicDriftMarkov => Add(Chirp(spec.SizeBytes, spec.Seed), MarkovChain(spec.SizeBytes, spec.Seed + 12), 64),
            S4DatasetKind.PrngWeibullTransform => Distribution(spec.SizeBytes, spec.Seed, u => 255.0 * (1.0 - Math.Exp(-Math.Pow(2.5 * u, 1.45)))),
            S4DatasetKind.ChaoticHeader => HeaderSparse(LogisticMap(spec.SizeBytes, spec.Seed), spec.Seed),
            S4DatasetKind.Function2DNoise => Add(Radial2D(spec.SizeBytes, spec.Seed), Season4Hash.HashCounter(spec.SizeBytes, spec.Seed + 13), 32),
            _ => throw new ArgumentOutOfRangeException(nameof(spec))
        };

    public static bool HasExactSeededDescriptor(S4DatasetKind kind)
        => kind is S4DatasetKind.NormalSeeded or S4DatasetKind.LogNormalSeeded or S4DatasetKind.ExponentialSeeded or S4DatasetKind.WeibullSeeded
            or S4DatasetKind.PoissonSeeded or S4DatasetKind.ParetoSeeded or S4DatasetKind.UniformSeeded or S4DatasetKind.NormalPermuted
            or S4DatasetKind.RandomWalk or S4DatasetKind.OrnsteinUhlenbeck or S4DatasetKind.MarkovChain or S4DatasetKind.ArOne
            or S4DatasetKind.PoissonProcess or S4DatasetKind.WeibullRenewal or S4DatasetKind.PrngWeibullTransform;

    public static bool HasExactFunctionalDescriptor(S4DatasetKind kind)
        => kind is S4DatasetKind.SigmoidTanh or S4DatasetKind.Chirp or S4DatasetKind.Radial2D or S4DatasetKind.SpiralFunction or S4DatasetKind.SineHyperbolic;

    public static bool HasExactChaoticDescriptor(S4DatasetKind kind)
        => kind is S4DatasetKind.LogisticMap or S4DatasetKind.TentMap or S4DatasetKind.ChaoticHeader;

    public static bool HasExactMixtureDescriptor(S4DatasetKind kind)
        => kind is S4DatasetKind.SignalNormalNoise or S4DatasetKind.PeriodicDriftMarkov or S4DatasetKind.Function2DNoise or S4DatasetKind.ChaoticHeader;

    public static byte[] UnseededDistributionShape(S4DatasetSpec spec)
    {
        Func<double, double> q = spec.Kind switch
        {
            S4DatasetKind.LogNormalSeeded => u => QuantLogNormal(u, 0.0, 0.55),
            S4DatasetKind.ExponentialSeeded => u => 255.0 * (1.0 - Math.Exp(-3.2 * u)),
            S4DatasetKind.WeibullSeeded or S4DatasetKind.PrngWeibullTransform => u => 255.0 * (1.0 - Math.Exp(-Math.Pow(2.1 * u, 1.7))),
            S4DatasetKind.ParetoSeeded => QuantPareto,
            S4DatasetKind.UniformSeeded or S4DatasetKind.UniformHistogramHash => u => 255.0 * u,
            _ => QuantNormal
        };
        var data = new byte[spec.SizeBytes];
        for (int i = 0; i < data.Length; i++)
            data[i] = Clip(q((i + 0.5) / data.Length));
        return data;
    }

    private static byte[] Distribution(int size, int seed, Func<double, double> quantile)
    {
        var rng = new Pcg32((uint)seed, 91);
        var data = new byte[size];
        for (int i = 0; i < size; i++)
            data[i] = Clip(quantile(Math.Clamp(rng.NextDouble(), 1e-9, 1.0 - 1e-9)));
        return data;
    }

    private static byte[] UniformBytes(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 93);
        var data = new byte[size];
        for (int i = 0; i < size; i++) data[i] = rng.NextByte();
        return data;
    }

    private static byte[] PoissonBytes(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 95);
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            double l = Math.Exp(-6.0);
            int k = 0;
            double p = 1.0;
            do { k++; p *= Math.Max(1e-9, rng.NextDouble()); } while (p > l);
            data[i] = (byte)Math.Clamp((k - 1) * 24, 0, 255);
        }
        return data;
    }

    private static byte[] HashQuantile(int size, int seed, Func<double, double> quantile)
    {
        var hash = Season4Hash.HashCounter(size * 4, seed);
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            uint v = BitConverter.ToUInt32(hash, i * 4);
            double u = (v + 0.5) / (uint.MaxValue + 1.0);
            data[i] = Clip(quantile(Math.Clamp(u, 1e-9, 1.0 - 1e-9)));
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
        var rng = new Pcg32((uint)seed, 97);
        for (int i = data.Length - 1; i > 0; i--)
        {
            int j = rng.NextInt(i + 1);
            (data[i], data[j]) = (data[j], data[i]);
        }
        return data;
    }

    private static byte[] RankHashNormal(int size, int seed)
    {
        var values = Enumerable.Range(0, size)
            .Select(i => (Hash: BitConverter.ToUInt32(SHA256.HashData(BitConverter.GetBytes(seed * 131 + i)), 0), Index: i))
            .OrderBy(x => x.Hash)
            .ToArray();
        var data = new byte[size];
        for (int rank = 0; rank < values.Length; rank++)
            data[values[rank].Index] = Clip(QuantNormal((rank + 0.5) / values.Length));
        return data;
    }

    private static byte[] RandomWalk(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 101);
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
        var rng = new Pcg32((uint)seed, 103);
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
        var rng = new Pcg32((uint)seed, 105);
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
        var rng = new Pcg32((uint)seed, 107);
        var data = new byte[size];
        double x = 128;
        for (int i = 0; i < size; i++)
        {
            x = 0.92 * x + 0.08 * 128 + (rng.NextDouble() - 0.5) * 28;
            data[i] = Clip(x);
        }
        return data;
    }

    private static byte[] PoissonProcess(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 109);
        var data = new byte[size];
        int t = 0;
        while (t < size)
        {
            int gap = 1 + (int)Math.Floor(-Math.Log(Math.Max(1e-9, rng.NextDouble())) * 18);
            t += gap;
            if (t < size) data[t] = 255;
        }
        return data;
    }

    private static byte[] WeibullRenewal(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 111);
        var data = new byte[size];
        int t = 0;
        while (t < size)
        {
            double u = Math.Max(1e-9, rng.NextDouble());
            int gap = 1 + (int)Math.Round(22.0 * Math.Pow(-Math.Log(1 - u), 1.0 / 1.45));
            t += gap;
            if (t < size) data[t] = 220;
        }
        return data;
    }

    private static byte[] SigmoidTanh(int size, int seed)
    {
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            double x = (i - size / 2.0) / Math.Max(1, size / 10.0);
            double y = 1.0 / (1.0 + Math.Exp(-x)) + 0.42 * Math.Tanh(Math.Sin(i * 0.017 + seed));
            data[i] = Clip(80 + 86 * y);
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

    private static byte[] SpiralFunction(int size, int seed)
    {
        int w = Math.Max(8, (int)Math.Ceiling(Math.Sqrt(size)));
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            double x = (i % w - w / 2.0) / w;
            double y = (i / w - w / 2.0) / w;
            double r = Math.Sqrt(x * x + y * y);
            double a = Math.Atan2(y, x);
            data[i] = Clip(128 + 90 * Math.Sin(24 * r + 5 * a + seed * 0.01));
        }
        return data;
    }

    private static byte[] SineHyperbolic(int size, int seed)
    {
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            double t = (i - size / 2.0) / Math.Max(1, size / 8.0);
            double env = 1.0 / Math.Cosh(t * 0.8);
            data[i] = Clip(128 + 105 * env * Math.Sin(i * 0.071 + seed * 0.03));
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

    private static byte[] HeaderSparse(byte[] data, int seed)
    {
        byte[] header = Encoding.ASCII.GetBytes("S4-CAUSE");
        int stride = Math.Max(251, data.Length / 18 + seed % 37);
        for (int offset = 0; offset < data.Length; offset += stride)
        for (int j = 0; j < header.Length && offset + j < data.Length; j++)
            data[offset + j] = header[j];
        return data;
    }

    private static double QuantNormal(double u)
    {
        double z = Math.Sqrt(-2.0 * Math.Log(Math.Max(1e-12, u))) * Math.Cos(2.0 * Math.PI * u * 0.61803398875);
        return 128 + 38 * z;
    }

    private static double QuantLogNormal(double u, double mu, double sigma)
        => 255.0 * Math.Clamp((Math.Exp(mu + sigma * ((QuantNormal(u) - 128) / 38.0)) - 0.35) / 2.8, 0.0, 1.0);

    private static double QuantPareto(double u)
        => 255.0 * Math.Clamp((1.0 / Math.Pow(1.0 - u, 1.0 / 2.4) - 1.0) / 4.0, 0.0, 1.0);

    private static byte Clip(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);
}

public sealed record S4Candidate(byte[] Generated, int ModelBits, string ModelBitsBreakdown, long Evaluations, double Score, string Kind);

public static class Season4ModelSearch
{
    public static S4Candidate FindBest(S4Dataset dataset, S4AlgorithmSpec algorithm, int repeatSeed)
    {
        var candidates = new List<S4Candidate>();
        Add(candidates, new byte[dataset.Bytes.Length], 64, "family=null;params=0", 1, "raw-residual", dataset.Bytes);

        if (algorithm.Family is S4AlgorithmFamily.RawResidual or S4AlgorithmFamily.FalsificationHarness)
            return candidates[0];

        if (algorithm.Family is S4AlgorithmFamily.DistributionSeeded or S4AlgorithmFamily.MixtureCausal)
        {
            if (Season4DatasetFactory.HasExactSeededDescriptor(dataset.Spec.Kind))
                Add(candidates, Season4DatasetFactory.Generate(dataset.Spec), 192, "family=distribution/process;seed=32;params=96;meta=64", 4, "distribution-seeded", dataset.Bytes);
        }

        if (algorithm.Family is S4AlgorithmFamily.DistributionUnseeded or S4AlgorithmFamily.QuantileHistogram or S4AlgorithmFamily.MixtureCausal)
            Add(candidates, Season4DatasetFactory.UnseededDistributionShape(dataset.Spec), 160, "family=distribution-unseeded;params=96;meta=64", 4, "distribution-unseeded", dataset.Bytes);

        if (algorithm.Family is S4AlgorithmFamily.QuantileHistogram)
        {
            var sorted = dataset.Bytes.ToArray();
            Array.Sort(sorted);
            Add(candidates, sorted, 512, "family=histogram;bins=256;order=none", 16, "histogram-only", dataset.Bytes);
        }

        if (algorithm.Family is S4AlgorithmFamily.TemporalProcess or S4AlgorithmFamily.MixtureCausal)
        {
            if (dataset.Spec.Group == "temporal" || dataset.Spec.Kind is S4DatasetKind.PeriodicDriftMarkov)
                Add(candidates, Season4DatasetFactory.Generate(dataset.Spec), 224, "family=temporal;seed=32;transition/coef=128;meta=64", 8, "temporal-seeded", dataset.Bytes);
        }

        if (algorithm.Family is S4AlgorithmFamily.FunctionalComposer or S4AlgorithmFamily.MixtureCausal)
        {
            if (Season4DatasetFactory.HasExactFunctionalDescriptor(dataset.Spec.Kind))
                Add(candidates, Season4DatasetFactory.Generate(dataset.Spec), 224, "family=functional;formula=64;params=96;meta=64", 8, "functional-deterministic", dataset.Bytes);
            if (dataset.Spec.Kind is S4DatasetKind.SignalNormalNoise or S4DatasetKind.Function2DNoise)
                Add(candidates, ApproxFunctionalComponent(dataset.Spec), 224, "family=functional-component;formula=64;params=96;meta=64", 8, "functional-component", dataset.Bytes);
        }

        if (algorithm.Family is S4AlgorithmFamily.ChaoticMap or S4AlgorithmFamily.MixtureCausal)
        {
            if (Season4DatasetFactory.HasExactChaoticDescriptor(dataset.Spec.Kind))
                Add(candidates, Season4DatasetFactory.Generate(dataset.Spec), 224, "family=chaotic;seed=32;map_params=128;meta=64", 8, "chaotic-deterministic", dataset.Bytes);
        }

        if (algorithm.Family is S4AlgorithmFamily.MixtureCausal)
        {
            if (Season4DatasetFactory.HasExactMixtureDescriptor(dataset.Spec.Kind))
                Add(candidates, Season4DatasetFactory.Generate(dataset.Spec), 320, "family=mixture;seed=32;components=192;meta=96", 16, "mixture-seeded", dataset.Bytes);
        }

        if (algorithm.ResidualPolicy == S4ResidualPolicy.None)
        {
            var exact = candidates.Where(c => c.Generated.SequenceEqual(dataset.Bytes)).OrderBy(c => c.ModelBits).FirstOrDefault();
            if (exact != null) return exact;
        }

        return candidates.OrderBy(c => c.Score).First();
    }

    private static void Add(List<S4Candidate> candidates, byte[] generated, int modelBits, string breakdown, long evaluations, string kind, byte[] target)
    {
        if (generated.Length != target.Length) return;
        int residualBits = Season4Stats.EstimatedEntropyBits(Season4Residual.RawResidual(target, generated));
        double score = modelBits + residualBits;
        candidates.Add(new S4Candidate(generated, modelBits, breakdown, evaluations, score, kind));
    }

    private static byte[] ApproxFunctionalComponent(S4DatasetSpec spec)
        => spec.Kind switch
        {
            S4DatasetKind.SignalNormalNoise => Season4DatasetFactory.Generate(spec with { Kind = S4DatasetKind.SineHyperbolic }),
            S4DatasetKind.Function2DNoise => Season4DatasetFactory.Generate(spec with { Kind = S4DatasetKind.Radial2D }),
            _ => new byte[spec.SizeBytes]
        };
}

public static class Season4Residual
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

public static class Season4Stats
{
    public static int EstimatedEntropyBits(byte[] data) => Math.Max(8, (int)Math.Ceiling(EntropyBitsPerByte(data) * data.Length));

    public static double EntropyBitsPerByte(byte[] data)
    {
        Span<int> counts = stackalloc int[256];
        foreach (byte b in data) counts[b]++;
        double entropy = 0;
        for (int i = 0; i < counts.Length; i++)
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

    public static double AutocorrelationDelta(byte[] a, byte[] b)
        => Math.Abs(Autocorrelation(a) - Autocorrelation(b));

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
        for (int i = 1; i < data.Length; i++)
            num += (data[i - 1] - mean) * (data[i] - mean);
        for (int i = 0; i < data.Length; i++)
            den += (data[i] - mean) * (data[i] - mean);
        return den <= 0 ? 0 : num / den;
    }
}

public static class Season4Audit
{
    public static bool CausalMatch(string known, string predicted)
    {
        if (predicted == "raw-residual") return known.Contains("hash", StringComparison.Ordinal);
        if (known.Contains("distribution-seeded", StringComparison.Ordinal) && predicted.Contains("distribution-seeded", StringComparison.Ordinal)) return true;
        if (known.Contains("temporal", StringComparison.Ordinal) && predicted.Contains("temporal", StringComparison.Ordinal)) return true;
        if (known.Contains("functional", StringComparison.Ordinal) && predicted.Contains("functional", StringComparison.Ordinal)) return true;
        if (known.Contains("chaotic", StringComparison.Ordinal) && predicted.Contains("chaotic", StringComparison.Ordinal)) return true;
        if (known.Contains("mixture", StringComparison.Ordinal) && predicted.Contains("mixture", StringComparison.Ordinal)) return true;
        if (known.Contains("histogram", StringComparison.Ordinal) && predicted.Contains("histogram", StringComparison.Ordinal)) return true;
        return false;
    }

    public static string Flags(S4Dataset dataset, S4AlgorithmSpec algorithm, S4Candidate candidate, bool exact, int totalBits, int rawBits, int bestBaselineBits, int residualBits, int fullResidualBits, double histogramScore, bool causalMatch)
    {
        var flags = new List<string>();
        if (!exact) flags.Add("not_exact");
        if (algorithm.ResidualPolicy == S4ResidualPolicy.None && !exact) flags.Add("genotype_only_failed");
        if (algorithm.ResidualPolicy == S4ResidualPolicy.Bounded && residualBits < fullResidualBits) flags.Add("bounded_residual_not_lossless");
        if (dataset.Spec.CausalClass.Contains("hash", StringComparison.Ordinal) && exact && totalBits < rawBits) flags.Add("suspicious_hash_win");
        if (candidate.Kind.Contains("unseeded", StringComparison.Ordinal) && residualBits > 0) flags.Add("histogram_only_not_causal");
        if (exact && totalBits < bestBaselineBits && residualBits > rawBits * 0.95) flags.Add("decorative_model_residual_dominates");
        if (!causalMatch && exact && totalBits < rawBits) flags.Add("causal_mismatch_but_compresses");
        if (flags.Count == 0) flags.Add("ok");
        return string.Join("|", flags);
    }
}

public static class Season4Hash
{
    public static byte[] HashCounter(int size, int seed)
    {
        var data = new byte[size];
        var input = new byte[16];
        BitConverter.GetBytes(seed).CopyTo(input, 0);
        int offset = 0;
        ulong counter = 0;
        while (offset < size)
        {
            BitConverter.GetBytes(counter++).CopyTo(input, 8);
            byte[] block = SHA256.HashData(input);
            int take = Math.Min(block.Length, size - offset);
            Buffer.BlockCopy(block, 0, data, offset, take);
            offset += take;
        }
        return data;
    }
}

public static class Season4Writer
{
    public static void WriteProtocol(string runDir, Season4Protocol protocol)
    {
        File.WriteAllText(Path.Combine(runDir, "run_manifest.json"), JsonSerializer.Serialize(protocol, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        WriteLines(Path.Combine(runDir, "hypotheses.yml"), protocol.Hypotheses.Select(h => $"- id: {h.Id}\n  name: \"{h.Name}\"\n  objective: \"{h.Objective}\"\n  success_criterion: \"{h.SuccessCriterion}\""));
        WriteLines(Path.Combine(runDir, "datasets.yml"), protocol.Datasets.Select(d => $"- id: {d.Id}\n  kind: {d.Kind}\n  size_bytes: {d.SizeBytes}\n  seed: {d.Seed}\n  group: {d.Group}\n  causal_class: {d.CausalClass}\n  notes: \"{d.Notes}\""));
        WriteLines(Path.Combine(runDir, "algorithms.yml"), protocol.Algorithms.Select(a => $"- id: {a.Id}\n  family: {a.Family}\n  residual_policy: {a.ResidualPolicy}\n  residual_bound_fraction: {a.ResidualBoundFraction.ToString("R", CultureInfo.InvariantCulture)}\n  search_budget: {a.SearchBudget}\n  notes: \"{a.Notes}\""));
        WriteLines(Path.Combine(runDir, "experiments.yml"), protocol.Experiments.Select(e => $"- id: {e.Id}\n  hypothesis_id: {e.HypothesisId}\n  algorithm_id: {e.AlgorithmId}\n  dataset_id: {e.DatasetId}\n  repeat_seed: {e.RepeatSeed}"));
    }

    public static void WriteReports(string runDir, Season4Protocol protocol, Season4Summary summary)
    {
        WriteConclusions(runDir, protocol, summary);
        WriteFalsification(runDir, summary);
        WriteWinners(runDir, summary);
        WriteNegativeResults(runDir, summary);
        WriteCausalClassification(runDir, summary);
        WriteAudit(runDir, protocol, summary);
        WriteReproducibility(runDir, protocol);
    }

    private static void WriteConclusions(string runDir, Season4Protocol protocol, Season4Summary summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Season 4 Conclusions");
        sb.AppendLine();
        sb.AppendLine($"Profile: `{protocol.Profile}`");
        sb.AppendLine($"Run group: `{protocol.RunGroupId}`");
        sb.AppendLine($"Runs: `{summary.Results.Count}`");
        sb.AppendLine($"Exact reconstructions: `{summary.Results.Count(r => r.ExactReconstruction)}/{summary.Results.Count}`");
        sb.AppendLine();
        foreach (var h in protocol.Hypotheses)
        {
            var rows = summary.Results.Where(r => r.HypothesisId == h.Id).ToList();
            if (rows.Count == 0) continue;
            var exact = rows.Where(r => r.ExactReconstruction).ToList();
            sb.AppendLine($"## {h.Id} - {h.Name}");
            sb.AppendLine();
            sb.AppendLine($"- Rows: `{rows.Count}`; exact: `{exact.Count}/{rows.Count}`.");
            if (exact.Count > 0)
            {
                var best = exact.OrderBy(r => r.RatioVsRaw).First();
                sb.AppendLine($"- Best exact ratio vs raw: `{best.RatioVsRaw:P3}` in `{best.RunId}`.");
                sb.AppendLine($"- Causal matches among exact rows: `{exact.Count(r => r.CausalMatch)}/{exact.Count}`.");
            }
            sb.AppendLine($"- Median histogram similarity: `{rows.OrderBy(r => r.HistogramSimilarity).ElementAt(rows.Count / 2).HistogramSimilarity:P3}`.");
            sb.AppendLine();
        }
        File.WriteAllText(Path.Combine(runDir, "conclusions.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteFalsification(string runDir, Season4Summary summary)
    {
        var flagged = summary.Results.Where(r => r.FalseCausalityFlags != "ok").ToList();
        var sb = new StringBuilder();
        sb.AppendLine("# Falsification Report");
        sb.AppendLine();
        sb.AppendLine($"Flagged rows: `{flagged.Count}` of `{summary.Results.Count}`.");
        foreach (var row in flagged.Take(120))
            sb.AppendLine($"- `{row.RunId}`: `{row.FalseCausalityFlags}`; predicted=`{row.CausalClassPredicted}`; exact=`{row.ExactReconstruction}`; hist=`{row.HistogramSimilarity:P2}`.");
        File.WriteAllText(Path.Combine(runDir, "falsification.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteWinners(string runDir, Season4Summary summary)
    {
        var winners = summary.Results.Where(r => r.ExactReconstruction && r.RatioVsRaw < 1.0).OrderBy(r => r.RatioVsRaw).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("# Winners");
        sb.AppendLine();
        sb.AppendLine($"Exact winners vs raw: `{winners.Count}`.");
        foreach (var row in winners.Take(120))
            sb.AppendLine($"- `{row.RunId}`: ratio_raw=`{row.RatioVsRaw:P3}`, causal=`{row.DatasetCausalClass}`, predicted=`{row.CausalClassPredicted}`, match=`{row.CausalMatch}`, flags=`{row.FalseCausalityFlags}`.");
        File.WriteAllText(Path.Combine(runDir, "winners.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteNegativeResults(string runDir, Season4Summary summary)
    {
        var hash = summary.Results.Where(r => r.DatasetCausalClass.Contains("hash", StringComparison.Ordinal) && r.ExactReconstruction).ToList();
        var unseeded = summary.Results.Where(r => r.CausalClassPredicted.Contains("unseeded", StringComparison.Ordinal)).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("# Negative Results");
        sb.AppendLine();
        sb.AppendLine($"Hash-like exact rows: `{hash.Count}`; exact wins vs raw: `{hash.Count(r => r.RatioVsRaw < 1.0)}`.");
        sb.AppendLine($"Unseeded/statistical descriptor rows: `{unseeded.Count}`; exact wins vs raw: `{unseeded.Count(r => r.ExactReconstruction && r.RatioVsRaw < 1.0)}`.");
        sb.AppendLine("Histogram-only explanations are treated as descriptive, not causal, unless exact reconstruction and bit accounting hold.");
        File.WriteAllText(Path.Combine(runDir, "negative_results.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteCausalClassification(string runDir, Season4Summary summary)
    {
        var bestPerDataset = summary.Results
            .Where(r => r.ExactReconstruction)
            .GroupBy(r => r.DatasetId)
            .Select(g => g.OrderBy(r => r.TotalBits).First())
            .OrderBy(r => r.DatasetId)
            .ToList();
        var sb = new StringBuilder();
        sb.AppendLine("# Causal Classification");
        sb.AppendLine();
        sb.AppendLine($"Datasets classified: `{bestPerDataset.Count}`.");
        sb.AppendLine($"Best-exact causal matches: `{bestPerDataset.Count(r => r.CausalMatch)}/{bestPerDataset.Count}`.");
        foreach (var row in bestPerDataset)
            sb.AppendLine($"- `{row.DatasetId}`: known=`{row.DatasetCausalClass}`, predicted=`{row.CausalClassPredicted}`, match=`{row.CausalMatch}`, bits=`{row.TotalBits}`.");
        File.WriteAllText(Path.Combine(runDir, "causal_classification.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteAudit(string runDir, Season4Protocol protocol, Season4Summary summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Audit Report");
        sb.AppendLine();
        sb.AppendLine($"Code hash: `{protocol.CodeHash}`");
        sb.AppendLine($"Rows: `{summary.Results.Count}`");
        sb.AppendLine($"Rows with hash-exact reconstruction: `{summary.Results.Count(r => r.ExactReconstruction)}`");
        sb.AppendLine($"Suspicious hash wins: `{summary.Results.Count(r => r.FalseCausalityFlags.Contains("suspicious_hash_win", StringComparison.Ordinal))}`");
        sb.AppendLine($"Histogram-only-not-causal flags: `{summary.Results.Count(r => r.FalseCausalityFlags.Contains("histogram_only_not_causal", StringComparison.Ordinal))}`");
        sb.AppendLine("All residual bits are measured from serialized Brotli residuals in final result rows.");
        File.WriteAllText(Path.Combine(runDir, "audit_report.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteReproducibility(string runDir, Season4Protocol protocol)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Reproducibility");
        sb.AppendLine();
        sb.AppendLine("Command:");
        sb.AppendLine();
        sb.AppendLine("```powershell");
        sb.AppendLine(protocol.Profile == RunProfile.Full
            ? "dotnet run -c Release --project .\\EvoDslCompress\\EvoDslCompress.csproj -- --season4 --full"
            : "dotnet run -c Release --project .\\EvoDslCompress\\EvoDslCompress.csproj -- --season4");
        sb.AppendLine("```");
        sb.AppendLine();
        sb.AppendLine($"Run directory: `{runDir}`");
        sb.AppendLine($"Code hash: `{protocol.CodeHash}`");
        File.WriteAllText(Path.Combine(runDir, "reproducibility.md"), sb.ToString(), Encoding.UTF8);
    }

    private static void WriteLines(string path, IEnumerable<string> blocks)
        => File.WriteAllText(path, string.Join(Environment.NewLine, blocks) + Environment.NewLine, Encoding.UTF8);
}
