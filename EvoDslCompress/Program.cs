using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Globalization;

namespace EvoDslCompress;

public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Any(a => a.StartsWith("--season7", StringComparison.OrdinalIgnoreCase)))
            return Season7Program.Run(args);

        if (args.Contains("--season6", StringComparer.OrdinalIgnoreCase))
            return Season6Program.Run(args);

        if (args.Contains("--season5", StringComparer.OrdinalIgnoreCase))
            return Season5Program.Run(args);

        if (args.Contains("--season4", StringComparer.OrdinalIgnoreCase))
            return Season4Program.Run(args);

        if (args.Contains("--season3", StringComparer.OrdinalIgnoreCase))
            return Season3Program.Run(args);

        if (args.Contains("--season2", StringComparer.OrdinalIgnoreCase))
            return Season2Program.Run(args);

        var profile = args.Contains("--full", StringComparer.OrdinalIgnoreCase)
            ? RunProfile.Full
            : RunProfile.Quick;

        var root = FindWorkspaceRoot();
        var seasonDir = Path.Combine(root, "research", "season-01");
        Directory.CreateDirectory(seasonDir);

        var protocol = SeasonProtocolFactory.Create(profile);
        ProtocolWriter.Write(seasonDir, protocol);

        var runner = new ExperimentRunner(protocol, seasonDir);
        var summary = runner.RunAll();
        ProtocolWriter.WriteConclusions(seasonDir, protocol, summary);

        Console.WriteLine();
        Console.WriteLine("===== SEASON 1 SUMMARY =====");
        Console.WriteLine($"Profile: {profile}");
        Console.WriteLine($"Runs: {summary.Results.Count}");
        Console.WriteLine($"Exact reconstructions: {summary.Results.Count(x => x.ExactReconstruction)}/{summary.Results.Count}");
        var evoResults = summary.Results.Where(x => x.AlgorithmFamily == "evo").ToList();
        Console.WriteLine($"Best Evo ratio vs raw: {evoResults.Min(x => x.RatioVsRaw):P3}");
        Console.WriteLine($"Best Evo ratio vs best baseline: {evoResults.Min(x => x.RatioVsBestBaseline):P3}");
        Console.WriteLine($"Results: {Path.Combine(seasonDir, "results.csv")}");
        Console.WriteLine($"Conclusions: {Path.Combine(seasonDir, "conclusions.md")}");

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

public enum RunProfile
{
    Quick,
    Full
}

public sealed record SeasonProtocol(
    RunProfile Profile,
    IReadOnlyList<HypothesisSpec> Hypotheses,
    IReadOnlyList<DatasetSpec> Datasets,
    IReadOnlyList<AlgorithmSpec> Algorithms,
    IReadOnlyList<ExperimentSpec> Experiments);

public sealed record HypothesisSpec(
    string Id,
    string Name,
    string Objective,
    string IndependentVariable,
    string DependentVariable,
    string SuccessCriterion,
    string DiscardCriterion);

public sealed record DatasetSpec(string Id, DatasetKind Kind, int SizeBytes, int Seed, string Notes);

public sealed record AlgorithmSpec(
    string Id,
    string Family,
    int Generations,
    int Population,
    int Trials,
    int MaxPatches,
    DslMode DslMode,
    ResidualMode ResidualMode,
    bool Guided,
    bool TargetConstants,
    int GuidedTries);

public sealed record ExperimentSpec(string Id, string HypothesisId, string AlgorithmId, string DatasetId);

public enum DatasetKind
{
    FibonacciTransform,
    Polynomial,
    PeriodicNoise,
    PrngSeeded,
    TextJson,
    BinaryPattern,
    CryptoRandom
}

public enum DslMode
{
    Compact,
    Extended,
    Conditional,
    Stateful,
    Segmented
}

public enum ResidualMode
{
    Xor,
    Delta
}

public static class SeasonProtocolFactory
{
    public static SeasonProtocol Create(RunProfile profile)
    {
        int generations = profile == RunProfile.Full ? 180 : 18;
        int population = profile == RunProfile.Full ? 90 : 16;
        int trials = profile == RunProfile.Full ? 3 : 1;
        int guidedTries = profile == RunProfile.Full ? 10 : 4;
        int[] sizes = profile == RunProfile.Full ? new[] { 1024, 4096, 16384 } : new[] { 1024, 4096 };

        var hypotheses = new List<HypothesisSpec>
        {
            new("H1", "Expresividad del DSL", "Medir si operadores mas expresivos reducen costo total.", "DslMode", "compressed_bits_total", "Alguna variante expresiva mejora la base en el mismo dataset.", "Sin mejora en ningun dataset controlado."),
            new("H2", "Guiado por target", "Medir si el guiado memetico aporta senal contabilizando bits.", "Guided/TargetConstants", "compressed_bits_total", "El guiado mejora el costo sin romper reconstruccion.", "Mejora solo cuando memoriza o no supera no guiado."),
            new("H3", "Residual codificado", "Medir modelo aproximado mas residual exacto.", "ResidualMode", "ratio_vs_raw", "model_bits + residual_bits + overhead_bits menor que raw_bits.", "Residual anula toda mejora del modelo."),
            new("H4", "Escalabilidad por tamano", "Medir amortizacion de modelo al crecer el bloque.", "SizeBytes", "ratio_vs_raw", "El ratio mejora con bloques mayores.", "El ratio empeora o se mantiene sin tendencia."),
            new("H5", "Clases de datos", "Mapear frontera entre estructura y alta entropia.", "DatasetKind", "ratio_vs_raw", "Mejor desempeno en datos estructurados que en crypto random.", "No diferencia clases de datos."),
            new("H6", "Comparacion contra compresores", "Comparar contra raw, gzip, deflate y brotli.", "AlgorithmFamily", "ratio_vs_best_baseline", "Superar el mejor baseline por 1% en algun dominio.", "No superar ningun baseline."),
            new("H7", "Costo computacional", "Relacionar tiempo de busqueda con mejora.", "Generations/Population", "wall_ms y ratio", "Mas presupuesto compra mejora medible.", "Mas presupuesto no mejora o es inviable.")
        };

        var datasets = new List<DatasetSpec>();
        foreach (var size in sizes)
        {
            datasets.Add(new($"fib-{size}", DatasetKind.FibonacciTransform, size, 101, "Fibonacci transformada bytewise."));
            datasets.Add(new($"poly-{size}", DatasetKind.Polynomial, size, 202, "Secuencia polinomial modular."));
            datasets.Add(new($"periodic-{size}", DatasetKind.PeriodicNoise, size, 303, "Senal periodica con ruido leve."));
            datasets.Add(new($"prng-{size}", DatasetKind.PrngSeeded, size, 404, "PRNG deterministico con seed desconocida para el algoritmo."));
            datasets.Add(new($"textjson-{size}", DatasetKind.TextJson, size, 505, "JSON/texto repetitivo sintetico."));
            datasets.Add(new($"binary-{size}", DatasetKind.BinaryPattern, size, 606, "Patrones binarios con headers y bloques repetidos."));
            datasets.Add(new($"crypto-{size}", DatasetKind.CryptoRandom, size, 707, "Aleatorio criptografico."));
        }

        var algorithms = new List<AlgorithmSpec>
        {
            new("A0-baseline-compact", "evo", generations, population, trials, 48, DslMode.Compact, ResidualMode.Xor, false, false, 0),
            new("A1-extended", "evo", generations, population, trials, 64, DslMode.Extended, ResidualMode.Xor, false, false, 0),
            new("A2-conditional", "evo", generations, population, trials, 64, DslMode.Conditional, ResidualMode.Xor, false, false, 0),
            new("A3-stateful", "evo", generations, population, trials, 72, DslMode.Stateful, ResidualMode.Xor, false, false, 0),
            new("A4-segmented-guided-clean", "evo", generations, population, trials, 72, DslMode.Segmented, ResidualMode.Xor, true, false, guidedTries),
            new("A5-guided-target-constants", "evo", generations, population, trials, 72, DslMode.Segmented, ResidualMode.Xor, true, true, guidedTries),
            new("A6-delta-residual", "evo", generations, population, trials, 64, DslMode.Extended, ResidualMode.Delta, false, false, 0),
            new("A7-budget-low", "evo", Math.Max(12, generations / 3), population, trials, 48, DslMode.Extended, ResidualMode.Xor, false, false, 0),
            new("A8-budget-high", "evo", generations * 2, population, trials, 64, DslMode.Extended, ResidualMode.Xor, false, false, 0)
        };

        var experiments = new List<ExperimentSpec>();
        AddExperiments(experiments, "H1", new[] { "A0-baseline-compact", "A1-extended", "A2-conditional", "A3-stateful" }, datasets.Where(d => d.Kind is DatasetKind.FibonacciTransform or DatasetKind.PeriodicNoise or DatasetKind.CryptoRandom));
        AddExperiments(experiments, "H2", new[] { "A1-extended", "A4-segmented-guided-clean", "A5-guided-target-constants" }, datasets.Where(d => d.Kind is DatasetKind.Polynomial or DatasetKind.PrngSeeded or DatasetKind.CryptoRandom));
        AddExperiments(experiments, "H3", new[] { "A1-extended", "A6-delta-residual" }, datasets.Where(d => d.Kind is DatasetKind.FibonacciTransform or DatasetKind.TextJson or DatasetKind.CryptoRandom));
        AddExperiments(experiments, "H4", new[] { "A1-extended" }, datasets.Where(d => d.Kind is DatasetKind.FibonacciTransform or DatasetKind.PeriodicNoise or DatasetKind.CryptoRandom));
        AddExperiments(experiments, "H5", new[] { "A1-extended" }, datasets);
        AddExperiments(experiments, "H6", new[] { "A1-extended", "A4-segmented-guided-clean" }, datasets.Where(d => d.Kind is DatasetKind.TextJson or DatasetKind.BinaryPattern or DatasetKind.CryptoRandom));
        AddExperiments(experiments, "H7", new[] { "A7-budget-low", "A1-extended", "A8-budget-high" }, datasets.Where(d => d.Kind is DatasetKind.PeriodicNoise or DatasetKind.CryptoRandom));

        return new SeasonProtocol(profile, hypotheses, datasets, algorithms, experiments);
    }

    private static void AddExperiments(List<ExperimentSpec> experiments, string hypothesisId, IEnumerable<string> algorithmIds, IEnumerable<DatasetSpec> datasets)
    {
        foreach (var algorithmId in algorithmIds)
        foreach (var dataset in datasets)
            experiments.Add(new($"{hypothesisId}-{algorithmId}-{dataset.Id}", hypothesisId, algorithmId, dataset.Id));
    }
}

public sealed class ExperimentRunner
{
    private readonly SeasonProtocol _protocol;
    private readonly string _seasonDir;
    private readonly string _resultsCsv;
    private readonly string _resultsJsonl;

    public ExperimentRunner(SeasonProtocol protocol, string seasonDir)
    {
        _protocol = protocol;
        _seasonDir = seasonDir;
        _resultsCsv = Path.Combine(seasonDir, "results.csv");
        _resultsJsonl = Path.Combine(seasonDir, "results.jsonl");
    }

    public SeasonSummary RunAll()
    {
        File.WriteAllText(_resultsCsv, ResultRow.CsvHeader + Environment.NewLine, Encoding.UTF8);
        File.WriteAllText(_resultsJsonl, string.Empty, Encoding.UTF8);

        var datasets = _protocol.Datasets.ToDictionary(x => x.Id, DatasetFactory.Create);
        var algorithms = _protocol.Algorithms.ToDictionary(x => x.Id);
        var baselineCache = new Dictionary<string, BaselineSet>();
        var results = new List<ResultRow>();

        int index = 0;
        foreach (var experiment in _protocol.Experiments)
        {
            index++;
            var dataset = datasets[experiment.DatasetId];
            var algorithm = algorithms[experiment.AlgorithmId];
            if (!baselineCache.TryGetValue(dataset.Spec.Id, out var baselines))
            {
                baselines = BaselineCompressors.Measure(dataset.Bytes);
                baselineCache[dataset.Spec.Id] = baselines;
            }

            Console.WriteLine($"[{index}/{_protocol.Experiments.Count}] {experiment.Id}");
            var result = RunExperiment(experiment, algorithm, dataset, baselines);
            results.Add(result);
            File.AppendAllText(_resultsCsv, result.ToCsv() + Environment.NewLine, Encoding.UTF8);
            File.AppendAllText(_resultsJsonl, JsonSerializer.Serialize(result) + Environment.NewLine, Encoding.UTF8);
        }

        return new SeasonSummary(results, baselineCache);
    }

    private static ResultRow RunExperiment(ExperimentSpec experiment, AlgorithmSpec algorithm, DatasetArtifact dataset, BaselineSet baselines)
    {
        var sw = Stopwatch.StartNew();
        var best = EvoSearch.Run(dataset.Bytes, algorithm);
        sw.Stop();

        var modelBytes = ModelCodec.Encode(best.Chromosome, algorithm);
        var generated = EvoDsl.Generate(dataset.Bytes.Length, best.Chromosome, algorithm.DslMode);
        var residual = ResidualCodec.Encode(dataset.Bytes, generated, algorithm.ResidualMode);
        var reconstruction = ResidualCodec.Decode(generated, residual, algorithm.ResidualMode);
        bool exact = dataset.Bytes.SequenceEqual(reconstruction);

        int modelBits = modelBytes.Length * 8;
        int residualBits = residual.Length * 8;
        int overheadBits = 256;
        int rawBits = dataset.Bytes.Length * 8;
        int totalBits = modelBits + residualBits + overheadBits;
        var bestBaseline = baselines.Best;

        return new ResultRow(
            RunId: experiment.Id,
            HypothesisId: experiment.HypothesisId,
            AlgorithmId: algorithm.Id,
            AlgorithmFamily: algorithm.Family,
            DatasetId: dataset.Spec.Id,
            DatasetKind: dataset.Spec.Kind.ToString(),
            DatasetSizeBytes: dataset.Spec.SizeBytes,
            Seed: dataset.Spec.Seed,
            RawBits: rawBits,
            ModelBits: modelBits,
            ResidualBits: residualBits,
            OverheadBits: overheadBits,
            CompressedBitsTotal: totalBits,
            RatioVsRaw: totalBits / (double)rawBits,
            RatioVsBestBaseline: totalBits / (double)Math.Max(1, bestBaseline.Bits),
            BestBaselineName: bestBaseline.Name,
            BestBaselineBits: bestBaseline.Bits,
            L1PerByte: Fitness.L1PerByte(dataset.Bytes, generated),
            BitMatch: Fitness.BitMatch(dataset.Bytes, generated),
            ExactReconstruction: exact,
            Generations: algorithm.Generations,
            Evaluations: best.Evaluations,
            WallMs: sw.ElapsedMilliseconds,
            CpuMs: sw.ElapsedMilliseconds,
            PeakMemoryMb: GC.GetTotalMemory(false) / (1024.0 * 1024.0),
            DatasetSha256: dataset.Sha256,
            BestScore: best.Score);
    }
}

public sealed record SeasonSummary(IReadOnlyList<ResultRow> Results, IReadOnlyDictionary<string, BaselineSet> Baselines);

public sealed record ResultRow(
    string RunId,
    string HypothesisId,
    string AlgorithmId,
    string AlgorithmFamily,
    string DatasetId,
    string DatasetKind,
    int DatasetSizeBytes,
    int Seed,
    int RawBits,
    int ModelBits,
    int ResidualBits,
    int OverheadBits,
    int CompressedBitsTotal,
    double RatioVsRaw,
    double RatioVsBestBaseline,
    string BestBaselineName,
    int BestBaselineBits,
    double L1PerByte,
    double BitMatch,
    bool ExactReconstruction,
    int Generations,
    long Evaluations,
    long WallMs,
    long CpuMs,
    double PeakMemoryMb,
    string DatasetSha256,
    double BestScore)
{
    public const string CsvHeader = "run_id,hypothesis_id,algorithm_id,algorithm_family,dataset_id,dataset_kind,dataset_size_bytes,seed,raw_bits,model_bits,residual_bits,overhead_bits,compressed_bits_total,ratio_vs_raw,ratio_vs_best_baseline,best_baseline_name,best_baseline_bits,l1_per_byte,bit_match,exact_reconstruction,generations,evaluations,wall_ms,cpu_ms,peak_memory_mb,dataset_sha256,best_score";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string ToCsv()
        => string.Join(",", new[]
        {
            RunId, HypothesisId, AlgorithmId, AlgorithmFamily, DatasetId, DatasetKind,
            DatasetSizeBytes.ToString(), Seed.ToString(), RawBits.ToString(), ModelBits.ToString(),
            ResidualBits.ToString(), OverheadBits.ToString(), CompressedBitsTotal.ToString(),
            RatioVsRaw.ToString("R", Inv), RatioVsBestBaseline.ToString("R", Inv), BestBaselineName,
            BestBaselineBits.ToString(), L1PerByte.ToString("R", Inv), BitMatch.ToString("R", Inv),
            ExactReconstruction.ToString(), Generations.ToString(), Evaluations.ToString(),
            WallMs.ToString(), CpuMs.ToString(), PeakMemoryMb.ToString("R", Inv), DatasetSha256,
            BestScore.ToString("R", Inv)
        });
}

public sealed record DatasetArtifact(DatasetSpec Spec, byte[] Bytes, string Sha256);

public static class DatasetFactory
{
    public static DatasetArtifact Create(DatasetSpec spec)
    {
        var bytes = spec.Kind switch
        {
            DatasetKind.FibonacciTransform => FibonacciTransform(spec.SizeBytes),
            DatasetKind.Polynomial => Polynomial(spec.SizeBytes),
            DatasetKind.PeriodicNoise => PeriodicNoise(spec.SizeBytes, spec.Seed),
            DatasetKind.PrngSeeded => Prng(spec.SizeBytes, spec.Seed),
            DatasetKind.TextJson => TextJson(spec.SizeBytes),
            DatasetKind.BinaryPattern => BinaryPattern(spec.SizeBytes),
            DatasetKind.CryptoRandom => CryptoRandom(spec.SizeBytes, spec.Seed),
            _ => throw new ArgumentOutOfRangeException(nameof(spec))
        };

        return new DatasetArtifact(spec, bytes, Sha256(bytes));
    }

    private static byte[] FibonacciTransform(int size)
    {
        var data = new byte[size];
        uint a = 1, b = 1;
        for (int i = 0; i < size; i++)
        {
            uint c = unchecked(a + b);
            a = b;
            b = c;
            data[i] = (byte)((2 * c + 1 + i) & 0xFF);
        }
        return data;
    }

    private static byte[] Polynomial(int size)
    {
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            uint x = (uint)i;
            data[i] = (byte)((3 * x * x * x + 17 * x * x + 91 * x + 7) & 0xFF);
        }
        return data;
    }

    private static byte[] PeriodicNoise(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 54);
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            double s = Math.Sin(i * 2.0 * Math.PI / 37.0) + Math.Cos(i * 2.0 * Math.PI / 113.0);
            int v = (int)Math.Round(128 + 52 * s + rng.NextInt(9) - 4);
            data[i] = (byte)Math.Clamp(v, 0, 255);
        }
        return data;
    }

    private static byte[] Prng(int size, int seed)
    {
        var rng = new Pcg32((uint)seed, 91);
        var data = new byte[size];
        for (int i = 0; i < size; i++)
            data[i] = (byte)rng.NextUInt();
        return data;
    }

    private static byte[] TextJson(int size)
    {
        var sb = new StringBuilder(size + 256);
        int i = 0;
        while (sb.Length < size)
        {
            sb.Append("{\"sensor\":\"alpha\",\"region\":\"north\",\"minute\":");
            sb.Append(i % 60);
            sb.Append(",\"value\":");
            sb.Append(100 + (i * 7) % 31);
            sb.Append(",\"status\":\"ok\"}\n");
            i++;
        }
        return Encoding.UTF8.GetBytes(sb.ToString()[..size]);
    }

    private static byte[] BinaryPattern(int size)
    {
        var data = new byte[size];
        var header = new byte[] { 69, 86, 79, 68, 83, 76, 45, 66, 76, 79, 67, 75, 0, 1, 2, 3 };
        for (int i = 0; i < size; i++)
        {
            if (i % 257 < header.Length) data[i] = header[i % 257];
            else data[i] = (byte)(((i / 16) ^ (i * 31) ^ 0xA5) & 0xFF);
        }
        return data;
    }

    private static byte[] CryptoRandom(int size, int seed)
    {
        var seedBytes = BitConverter.GetBytes(seed);
        var data = new byte[size];
        int offset = 0;
        uint counter = 0;
        var blockInput = new byte[8];
        while (offset < size)
        {
            Array.Copy(seedBytes, blockInput, seedBytes.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(blockInput.AsSpan(4), counter++);
            var hash = SHA256.HashData(blockInput);
            int take = Math.Min(hash.Length, size - offset);
            Array.Copy(hash, 0, data, offset, take);
            offset += take;
        }
        return data;
    }

    private static string Sha256(byte[] bytes)
        => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}

public sealed record BaselineResult(string Name, int Bits, bool Available, long WallMs);

public sealed record BaselineSet(IReadOnlyList<BaselineResult> Results)
{
    public BaselineResult Best => Results.Where(x => x.Available).OrderBy(x => x.Bits).First();
}

public static class BaselineCompressors
{
    public static BaselineSet Measure(byte[] input)
    {
        var results = new List<BaselineResult>
        {
            new("raw", input.Length * 8, true, 0),
            Compress("gzip-optimal", input, s => new GZipStream(s, CompressionLevel.SmallestSize, leaveOpen: true)),
            Compress("deflate-optimal", input, s => new DeflateStream(s, CompressionLevel.SmallestSize, leaveOpen: true)),
            Compress("brotli-optimal", input, s => new BrotliStream(s, CompressionLevel.SmallestSize, leaveOpen: true))
        };
        return new BaselineSet(results);
    }

    private static BaselineResult Compress(string name, byte[] input, Func<Stream, Stream> create)
    {
        var sw = Stopwatch.StartNew();
        using var ms = new MemoryStream();
        using (var cs = create(ms))
            cs.Write(input, 0, input.Length);
        sw.Stop();
        return new BaselineResult(name, checked((int)ms.Length * 8), true, sw.ElapsedMilliseconds);
    }
}

public sealed record EvoResult(Chromosome Chromosome, double Score, long Evaluations);

public static class EvoSearch
{
    public static EvoResult Run(byte[] target, AlgorithmSpec spec)
    {
        var rng = new Pcg32((uint)(target.Length * 31 + spec.Id.GetHashCode()), 144);
        Chromosome best = Chromosome.Random(rng, spec.MaxPatches);
        double bestScore = double.NegativeInfinity;
        long evaluations = 0;

        var population = new List<Chromosome>(spec.Population);
        for (int i = 0; i < spec.Population; i++)
            population.Add(Chromosome.Random(rng, spec.MaxPatches));

        for (int gen = 0; gen < spec.Generations; gen++)
        {
            var scored = new List<(Chromosome Chr, double Score)>(population.Count);
            foreach (var chr in population)
            {
                var score = Score(target, chr, spec);
                evaluations++;
                scored.Add((chr, score));
                if (score > bestScore)
                {
                    bestScore = score;
                    best = chr.Clone();
                }
            }

            scored.Sort((a, b) => b.Score.CompareTo(a.Score));
            var next = new List<Chromosome>(spec.Population)
            {
                scored[0].Chr.Clone(),
                scored[Math.Min(1, scored.Count - 1)].Chr.Clone()
            };

            while (next.Count < spec.Population)
            {
                var parentA = Tournament(scored, rng);
                var parentB = Tournament(scored, rng);
                var child = Chromosome.Crossover(parentA, parentB, rng, spec.MaxPatches);
                child.Mutate(rng, spec.MaxPatches, gen);
                if (spec.Guided && rng.NextDouble() < 0.18)
                    GuidedImprove(target, child, spec, rng);
                next.Add(child);
            }

            population = next;
        }

        return new EvoResult(best, bestScore, evaluations);
    }

    private static Chromosome Tournament(IReadOnlyList<(Chromosome Chr, double Score)> scored, Pcg32 rng)
    {
        int best = rng.NextInt(scored.Count);
        for (int i = 0; i < 4; i++)
        {
            int candidate = rng.NextInt(scored.Count);
            if (scored[candidate].Score > scored[best].Score)
                best = candidate;
        }
        return scored[best].Chr;
    }

    private static double Score(byte[] target, Chromosome chr, AlgorithmSpec spec)
    {
        var generated = EvoDsl.Generate(target.Length, chr, spec.DslMode);
        int totalBits = ModelCodec.EstimatedBits(chr, spec) + ResidualCodec.EstimatedBits(target, generated, spec.ResidualMode) + 256;
        double l1 = Fitness.L1PerByte(target, generated);
        double bitMatch = Fitness.BitMatch(target, generated);
        return -totalBits + (bitMatch * 256.0) - l1;
    }

    private static void GuidedImprove(byte[] target, Chromosome chr, AlgorithmSpec spec, Pcg32 rng)
    {
        if (chr.Patches.Length == 0) return;
        int index = rng.NextInt(target.Length);
        byte original = target[index];
        var gen = EvoDsl.Generate(target.Length, chr, spec.DslMode);
        int currentError = Math.Abs(original - gen[index]);
        int bestError = currentError;
        Patch bestPatch = chr.Patches[rng.NextInt(chr.Patches.Length)];

        for (int i = 0; i < Math.Max(1, spec.GuidedTries); i++)
        {
            var p = Patch.Random(rng);
            p.Start = (byte)Math.Clamp(index * 255 / Math.Max(1, target.Length - 1), 0, 255);
            p.End = p.Start;
            if (spec.TargetConstants)
                p.K = (uint)(original | (original << 8) | (original << 16) | (original << 24));
            else
                p.K = EvoDsl.Hash32((uint)(original ^ index ^ i));

            var clone = chr.Clone();
            clone.Patches[rng.NextInt(clone.Patches.Length)] = p;
            var test = EvoDsl.Generate(target.Length, clone, spec.DslMode);
            int error = Math.Abs(original - test[index]);
            if (error < bestError)
            {
                bestError = error;
                bestPatch = p;
            }
        }

        if (bestError < currentError)
            chr.Patches[rng.NextInt(chr.Patches.Length)] = bestPatch;
    }
}

public sealed class Chromosome
{
    public uint Seed { get; set; }
    public byte[] InitOps { get; }
    public Patch[] Patches { get; }

    public Chromosome(uint seed, byte[] initOps, Patch[] patches)
    {
        Seed = seed;
        InitOps = initOps;
        Patches = patches;
    }

    public static Chromosome Random(Pcg32 rng, int maxPatches)
    {
        var init = new byte[4];
        for (int i = 0; i < init.Length; i++) init[i] = rng.NextByte();
        int count = 1 + rng.NextInt(Math.Max(1, maxPatches));
        var patches = new Patch[count];
        for (int i = 0; i < patches.Length; i++) patches[i] = Patch.Random(rng);
        return new Chromosome(rng.NextUInt(), init, patches);
    }

    public Chromosome Clone()
        => new(Seed, (byte[])InitOps.Clone(), Patches.ToArray());

    public static Chromosome Crossover(Chromosome a, Chromosome b, Pcg32 rng, int maxPatches)
    {
        var init = new byte[a.InitOps.Length];
        for (int i = 0; i < init.Length; i++)
            init[i] = (rng.NextUInt() & 1) == 0 ? a.InitOps[i] : b.InitOps[i];

        int cutA = rng.NextInt(a.Patches.Length + 1);
        int cutB = rng.NextInt(b.Patches.Length + 1);
        var patches = new List<Patch>(maxPatches);
        for (int i = 0; i < cutA && patches.Count < maxPatches; i++) patches.Add(a.Patches[i]);
        for (int i = cutB; i < b.Patches.Length && patches.Count < maxPatches; i++) patches.Add(b.Patches[i]);
        while (patches.Count == 0) patches.Add(Patch.Random(rng));

        return new Chromosome((rng.NextUInt() & 1) == 0 ? a.Seed : b.Seed, init, patches.ToArray());
    }

    public void Mutate(Pcg32 rng, int maxPatches, int generation)
    {
        double rate = generation < 10 ? 0.35 : 0.18;
        if (rng.NextDouble() < rate) Seed ^= rng.NextUInt();
        if (rng.NextDouble() < rate)
            InitOps[rng.NextInt(InitOps.Length)] ^= (byte)(1 << rng.NextInt(8));
        if (Patches.Length > 0 && rng.NextDouble() < 0.50)
        {
            int index = rng.NextInt(Patches.Length);
            var patch = Patches[index];
            patch.Mutate(rng);
            Patches[index] = patch;
        }
    }
}

public struct Patch
{
    public byte Op;
    public byte Start;
    public byte End;
    public byte Step;
    public uint K;

    public static Patch Random(Pcg32 rng)
        => new() { Op = rng.NextByte(), Start = rng.NextByte(), End = rng.NextByte(), Step = rng.NextByte(), K = rng.NextUInt() };

    public void Mutate(Pcg32 rng)
    {
        switch (rng.NextInt(5))
        {
            case 0: Op ^= (byte)(1 << rng.NextInt(8)); break;
            case 1: Start = rng.NextByte(); break;
            case 2: End = rng.NextByte(); break;
            case 3: Step = rng.NextByte(); break;
            default: K ^= rng.NextUInt(); break;
        }
    }
}

public static class EvoDsl
{
    public static byte[] Generate(int length, Chromosome chr, DslMode mode)
    {
        var data = new byte[length];
        uint a = 0x12345678u ^ chr.Seed;
        uint b = 0x9ABCDEF0u;
        uint c = 0x0F1E2D3Cu;

        foreach (var op in chr.InitOps)
        {
            a = Hash32(a ^ op);
            b = unchecked(b + Rotate(Hash32(op + c), op & 31));
            c ^= unchecked(a + b + op);
        }

        for (int i = 0; i < length; i++)
        {
            a = unchecked(a + 0x9E3779B9u);
            uint v = Hash32(a ^ (uint)i * 0x85EBCA6Bu ^ b);
            if (mode is DslMode.Stateful or DslMode.Segmented)
            {
                b = unchecked(b + Rotate(v, i & 31));
                c ^= Hash32(v + (uint)i);
                v ^= c;
            }
            data[i] = (byte)v;
        }

        foreach (var patch in chr.Patches)
            ApplyPatch(data, patch, mode);

        return data;
    }

    private static void ApplyPatch(byte[] data, Patch patch, DslMode mode)
    {
        int start = MapByte(patch.Start, data.Length);
        int end = MapByte(patch.End, data.Length);
        if (end < start) (start, end) = (end, start);
        int step = 1 + (int)(((long)patch.Step * patch.Step * Math.Max(1, data.Length - 1)) / (255L * 255L));
        if (mode == DslMode.Segmented)
            step = Math.Max(1, step / 2);

        for (int i = start; i <= end && i >= 0 && i < data.Length; i += step)
            data[i] = ApplyOp(data[i], i, patch, mode);
    }

    private static byte ApplyOp(byte value, int index, Patch patch, DslMode mode)
    {
        uint k = Hash32(patch.K ^ (uint)index);
        int opLimit = mode switch
        {
            DslMode.Compact => 16,
            DslMode.Extended => 64,
            DslMode.Conditional => 96,
            DslMode.Stateful => 128,
            DslMode.Segmented => 160,
            _ => 16
        };
        int op = patch.Op % opLimit;
        int fam = op / 16;
        int var = op & 15;
        byte kb = (byte)(k >> ((var & 3) * 8));

        return fam switch
        {
            0 => (byte)(value ^ kb),
            1 => (byte)(value + kb + index * (1 + var)),
            2 => (byte)Rotate(value, (var + kb) & 7),
            3 => (byte)Hash32((uint)(value | (index << 8)) ^ k),
            4 => Conditional(value, index, kb, var),
            5 => (byte)((value + Wave(index + kb, var)) >> 1),
            6 => (byte)(value ^ (byte)BitOperations.PopCount((uint)(index ^ k))),
            7 => (byte)((value & (byte)~kb) | ((index + var) & kb)),
            8 => (byte)(value + ((index & 1) == 0 ? kb : -kb)),
            9 => (byte)(Hash32(k + value) ^ Rotate((uint)value, var)),
            _ => value
        };
    }

    private static byte Conditional(byte value, int index, byte k, int var)
    {
        bool cond = (var & 1) == 0 ? ((value ^ k) & 0x80) != 0 : (BitOperations.PopCount((uint)(value ^ index)) > 4);
        return cond ? (byte)(value + k) : (byte)(value ^ Rotate(k, var & 7));
    }

    private static byte Wave(int index, int var)
    {
        double angle = (index % 256) * Math.PI * 2.0 / 256.0;
        double v = (var & 1) == 0 ? Math.Sin(angle) : Math.Cos(angle);
        return (byte)Math.Clamp((int)Math.Round((v * 0.5 + 0.5) * 255.0), 0, 255);
    }

    private static int MapByte(byte b, int length)
    {
        if (length <= 1) return 0;
        double t = b / 255.0;
        return Math.Clamp((int)Math.Round(Math.Pow(t, 0.72) * (length - 1)), 0, length - 1);
    }

    public static uint Hash32(uint x)
    {
        x ^= x >> 16;
        x = unchecked(x * 0x85EBCA6Bu);
        x ^= x >> 13;
        x = unchecked(x * 0xC2B2AE3Du);
        x ^= x >> 16;
        return x;
    }

    private static uint Rotate(uint x, int r) => BitOperations.RotateLeft(x, r & 31);
}

public static class ModelCodec
{
    public static byte[] Encode(Chromosome chr, AlgorithmSpec spec)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)1);
        bw.Write((byte)spec.DslMode);
        bw.Write(chr.Seed);
        bw.Write((byte)chr.InitOps.Length);
        bw.Write(chr.InitOps);
        bw.Write((ushort)chr.Patches.Length);
        foreach (var p in chr.Patches)
        {
            bw.Write(p.Op);
            bw.Write(p.Start);
            bw.Write(p.End);
            bw.Write(p.Step);
            bw.Write(p.K);
        }
        return ms.ToArray();
    }

    public static int EstimatedBits(Chromosome chr, AlgorithmSpec spec) => Encode(chr, spec).Length * 8;
}

public static class ResidualCodec
{
    public static int EstimatedBits(byte[] target, byte[] generated, ResidualMode mode)
    {
        Span<int> counts = stackalloc int[256];
        for (int i = 0; i < target.Length; i++)
        {
            byte r = mode == ResidualMode.Xor
                ? (byte)(target[i] ^ generated[i])
                : unchecked((byte)(target[i] - generated[i]));
            counts[r]++;
        }

        double entropy = 0;
        for (int i = 0; i < counts.Length; i++)
        {
            int count = counts[i];
            if (count == 0) continue;
            double p = count / (double)target.Length;
            entropy -= p * Math.Log2(p);
        }

        return Math.Max(8, (int)Math.Ceiling(entropy * target.Length));
    }

    public static byte[] Encode(byte[] target, byte[] generated, ResidualMode mode)
    {
        var residual = new byte[target.Length];
        for (int i = 0; i < target.Length; i++)
        {
            residual[i] = mode == ResidualMode.Xor
                ? (byte)(target[i] ^ generated[i])
                : unchecked((byte)(target[i] - generated[i]));
        }
        return CompressResidual(residual);
    }

    public static byte[] Decode(byte[] generated, byte[] encodedResidual, ResidualMode mode)
    {
        var residual = DecompressResidual(encodedResidual);
        var target = new byte[generated.Length];
        for (int i = 0; i < target.Length; i++)
        {
            target[i] = mode == ResidualMode.Xor
                ? (byte)(generated[i] ^ residual[i])
                : unchecked((byte)(generated[i] + residual[i]));
        }
        return target;
    }

    private static byte[] CompressResidual(byte[] residual)
    {
        using var ms = new MemoryStream();
        using (var bs = new BrotliStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
            bs.Write(residual, 0, residual.Length);
        return ms.ToArray();
    }

    private static byte[] DecompressResidual(byte[] encoded)
    {
        using var input = new MemoryStream(encoded);
        using var bs = new BrotliStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        bs.CopyTo(output);
        return output.ToArray();
    }
}

public static class Fitness
{
    public static double L1PerByte(byte[] a, byte[] b)
    {
        long sum = 0;
        for (int i = 0; i < a.Length; i++)
            sum += Math.Abs(a[i] - b[i]);
        return sum / (double)a.Length;
    }

    public static double BitMatch(byte[] a, byte[] b)
    {
        long eq = 0;
        for (int i = 0; i < a.Length; i++)
            eq += 8 - BitOperations.PopCount((uint)(a[i] ^ b[i]));
        return eq / (double)(a.Length * 8);
    }
}

public sealed class Pcg32
{
    private ulong _state;
    private readonly ulong _inc;

    public Pcg32(uint seed, uint seq)
    {
        _state = 0UL;
        _inc = ((ulong)seq << 1) | 1UL;
        NextUInt();
        _state += seed;
        NextUInt();
    }

    public uint NextUInt()
    {
        ulong old = _state;
        _state = old * 6364136223846793005UL + _inc;
        uint xorshifted = (uint)(((old >> 18) ^ old) >> 27);
        int rot = (int)(old >> 59);
        return (xorshifted >> rot) | (xorshifted << ((-rot) & 31));
    }

    public int NextInt(int maxExclusive) => maxExclusive <= 1 ? 0 : (int)(NextUInt() % (uint)maxExclusive);

    public double NextDouble() => (NextUInt() >> 8) * (1.0 / (1u << 24));

    public byte NextByte() => (byte)(NextUInt() & 0xFF);
}

public static class ProtocolWriter
{
    public static void Write(string seasonDir, SeasonProtocol protocol)
    {
        WriteLines(Path.Combine(seasonDir, "hypotheses.yml"), protocol.Hypotheses.Select(h =>
            $"- id: {h.Id}\n  name: \"{h.Name}\"\n  objective: \"{h.Objective}\"\n  independent_variable: \"{h.IndependentVariable}\"\n  dependent_variable: \"{h.DependentVariable}\"\n  success_criterion: \"{h.SuccessCriterion}\"\n  discard_criterion: \"{h.DiscardCriterion}\""));

        WriteLines(Path.Combine(seasonDir, "datasets.yml"), protocol.Datasets.Select(d =>
            $"- id: {d.Id}\n  kind: {d.Kind}\n  size_bytes: {d.SizeBytes}\n  seed: {d.Seed}\n  notes: \"{d.Notes}\""));

        WriteLines(Path.Combine(seasonDir, "algorithms.yml"), protocol.Algorithms.Select(a =>
            $"- id: {a.Id}\n  family: {a.Family}\n  generations: {a.Generations}\n  population: {a.Population}\n  trials: {a.Trials}\n  max_patches: {a.MaxPatches}\n  dsl_mode: {a.DslMode}\n  residual_mode: {a.ResidualMode}\n  guided: {a.Guided.ToString().ToLowerInvariant()}\n  target_constants: {a.TargetConstants.ToString().ToLowerInvariant()}\n  guided_tries: {a.GuidedTries}"));

        WriteLines(Path.Combine(seasonDir, "experiments.yml"), protocol.Experiments.Select(e =>
            $"- id: {e.Id}\n  hypothesis_id: {e.HypothesisId}\n  algorithm_id: {e.AlgorithmId}\n  dataset_id: {e.DatasetId}"));

        File.WriteAllText(Path.Combine(seasonDir, "README.md"), BuildReadme(protocol), Encoding.UTF8);
    }

    public static void WriteConclusions(string seasonDir, SeasonProtocol protocol, SeasonSummary summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Season 1 Conclusions");
        sb.AppendLine();
        sb.AppendLine($"Profile: `{protocol.Profile}`");
        sb.AppendLine($"Runs: `{summary.Results.Count}`");
        sb.AppendLine();
        sb.AppendLine("## General Findings");
        sb.AppendLine();
        var evo = summary.Results.Where(x => x.AlgorithmFamily == "evo").ToList();
        var bestRaw = evo.OrderBy(x => x.RatioVsRaw).First();
        var bestBaseline = evo.OrderBy(x => x.RatioVsBestBaseline).First();
        sb.AppendLine($"- Best Evo ratio vs raw: `{bestRaw.RatioVsRaw:P3}` in `{bestRaw.RunId}`.");
        sb.AppendLine($"- Best Evo ratio vs best baseline: `{bestBaseline.RatioVsBestBaseline:P3}` in `{bestBaseline.RunId}`.");
        sb.AppendLine($"- Exact reconstructions: `{evo.Count(x => x.ExactReconstruction)}/{evo.Count}`.");
        sb.AppendLine("- Current first implementation uses Brotli-compressed residuals, so wins require the learned model to reduce residual size enough to pay for model overhead.");
        sb.AppendLine();

        foreach (var h in protocol.Hypotheses)
        {
            var rows = summary.Results.Where(r => r.HypothesisId == h.Id).ToList();
            if (rows.Count == 0) continue;
            var best = rows.OrderBy(r => r.RatioVsRaw).First();
            bool beatsRaw = rows.Any(r => r.RatioVsRaw < 1.0);
            bool beatsBaselineByOne = rows.Any(r => r.RatioVsBestBaseline <= 0.99);
            string status = beatsBaselineByOne ? "partially supported against baseline" : beatsRaw ? "supported against raw only" : "not supported in this run";
            sb.AppendLine($"## {h.Id}: {h.Name}");
            sb.AppendLine();
            sb.AppendLine($"Status: **{status}**.");
            sb.AppendLine($"Best run: `{best.RunId}` with ratio_vs_raw `{best.RatioVsRaw:P3}` and ratio_vs_best_baseline `{best.RatioVsBestBaseline:P3}`.");
            sb.AppendLine($"Interpretation: {Interpret(h.Id, rows)}");
            sb.AppendLine();
        }

        File.WriteAllText(Path.Combine(seasonDir, "conclusions.md"), sb.ToString(), Encoding.UTF8);
    }

    private static string Interpret(string hypothesisId, IReadOnlyList<ResultRow> rows)
    {
        return hypothesisId switch
        {
            "H1" => "Compare expressive variants by total stored bits; use the best row to decide which DSL family deserves a larger budget.",
            "H2" => "If guided variants improve only with target constants, the gain should be treated as encoded target information, not free structure discovery.",
            "H3" => "Residual cost dominates the truth of lossless compression; approximation metrics alone are not sufficient.",
            "H4" => "Look for decreasing ratio as dataset_size_bytes grows; that would indicate model amortization.",
            "H5" => "Structured datasets should beat crypto random; failure to separate them suggests weak DSL/search alignment.",
            "H6" => "A publishable compression claim requires ratio_vs_best_baseline <= 0.99 on exact reconstruction.",
            "H7" => "Compare budget-low/default/high rows to estimate time-quality slope.",
            _ => "Review row-level metrics."
        };
    }

    private static string BuildReadme(SeasonProtocol protocol)
        => $"""
# EvoDslCompress Season 1

This folder is generated by `dotnet run -c Release --project EvoDslCompress`.

Primary metric:

```text
compressed_bits_total = model_bits + residual_bits + overhead_bits
```

Profile: `{protocol.Profile}`

Artifacts:

- `hypotheses.yml`: hypothesis registry.
- `algorithms.yml`: algorithm variants.
- `datasets.yml`: deterministic datasets.
- `experiments.yml`: run matrix.
- `results.csv`: tabular results.
- `results.jsonl`: one JSON result per run.
- `conclusions.md`: automatic first-pass interpretation.

""";

    private static void WriteLines(string path, IEnumerable<string> blocks)
        => File.WriteAllText(path, string.Join(Environment.NewLine, blocks) + Environment.NewLine, Encoding.UTF8);
}
