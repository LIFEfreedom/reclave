using System.Numerics;
using Reclave.Formats.Animations;
using Reclave.Formats.Models;

namespace Reclave.XdfDump;

/// <summary>Checks of animation sets, animation lists, skeletons and bone weights.</summary>
internal static partial class Program
{
    private static int XsaCheck(string root)
    {
        var sets = new SortedDictionary<string, AnimationSet>(StringComparer.OrdinalIgnoreCase);
        var failed = 0;
        foreach (var path in Directory.EnumerateFiles(root, "*.xsa", SearchOption.AllDirectories))
        {
            try
            {
                sets[Path.ChangeExtension(Path.GetRelativePath(root, path), null)] = AnimationSet.Open(path);
            }
            catch (InvalidDataException e)
            {
                Console.WriteLine($"FAIL {path}: {e.Message}");
                failed++;
            }
        }

        var sequences = sets.Values.SelectMany(set => set.Sequences).ToList();
        var nonEmpty = sequences.Where(sequence => sequence.Keys.Count > 0).ToList();
        var keys = nonEmpty.SelectMany(sequence => sequence.Keys).ToList();
        Console.WriteLine(Invariant($"{sets.Count} files, {sequences.Count} sequences ({sequences.Count - nonEmpty.Count} empty), failed {failed}"));
        Console.WriteLine(Invariant($"{keys.Count} keys, {keys.Sum(key => key.Rotations.Length)} rotation keys, {keys.Sum(key => key.Moves.Length)} move keys"));
        Console.WriteLine("sequence versions: " + Counts(sequences.Select(sequence => Invariant($"0x{sequence.Version:X}"))));
        Console.WriteLine("key versions: " + Counts(keys.Select(key => Invariant($"0x{key.Version:X}"))));
        Console.WriteLine("(rotation, move) tracks of key 0: " + Counts(nonEmpty.Select(sequence => Invariant($"({sequence.RotationTracks},{sequence.MoveTracks})"))));
        Console.WriteLine(Invariant($"sequences whose later keys have more tracks than key 0: {nonEmpty.Count(sequence => sequence.Keys.Any(key => key.Rotations.Length != sequence.RotationTracks || key.Moves.Length != sequence.MoveTracks))}"));
        var zero = nonEmpty.Sum(sequence => sequence.Keys.Count(key => key.Duration <= 0));
        var zeroAfterLoop = nonEmpty.Count(sequence => sequence.Loops && sequence.LoopEnd < sequence.Keys.Count - 1 && sequence.Keys[^1].Duration <= 0);
        Console.WriteLine(Invariant($"key duration: min {keys.Min(key => key.Duration):0.######}, max {keys.Max(key => key.Duration):0.####}; zero {zero} (the last key after a loop: {zeroAfterLoop})"));
        Console.WriteLine(Invariant($"sequence duration: min {nonEmpty.Min(sequence => sequence.Duration):0.####}, max {nonEmpty.Max(sequence => sequence.Duration):0.####}, sum {nonEmpty.Sum(sequence => (double)sequence.Duration):0.#}"));
        Console.WriteLine(Invariant($"loops: {nonEmpty.Count(sequence => sequence.Loops)}, from key 0 to the last key: {nonEmpty.Count(sequence => sequence.Loops && sequence.LoopStart == 0 && sequence.LoopEnd == sequence.Keys.Count - 1)}"));
        Console.WriteLine("flag bits: " + string.Join(", ", Enumerable.Range(0, 16)
            .Select(bit => (Bit: 1 << bit, Count: sequences.Count(sequence => ((int)sequence.Flags & (1 << bit)) != 0)))
            .Where(item => item.Count > 0)
            .Select(item => Invariant($"0x{item.Bit:X} {item.Count}"))));
        var pairs = 0;
        var flips = 0;
        var notUnit = 0;
        foreach (var sequence in nonEmpty)
        {
            for (var i = 0; i < sequence.Keys.Count; i++)
            {
                var rotations = sequence.Keys[i].Rotations;
                notUnit += rotations.Count(q => MathF.Abs(q.Length() - 1) > 1e-5f || q.W < 0);
                if (i + 1 < sequence.Keys.Count)
                {
                    var next = sequence.Keys[i + 1].Rotations;
                    for (var r = 0; r < Math.Min(rotations.Length, next.Length); r++)
                    {
                        pairs++;
                        flips += Quaternion.Dot(rotations[r], next[r]) < 0 ? 1 : 0;
                    }
                }
            }
        }

        Console.WriteLine(Invariant($"rotations not unit or with w < 0: {notUnit}; neighbouring keys of a track with a negative dot product: {flips} of {pairs}"));
        Console.WriteLine("event sound (e): " + Counts(keys.Where(key => key.Event.Sound != 0).Select(key => Invariant($"{key.Event.Sound}"))));
        Console.WriteLine("event type (b): " + Counts(keys.Where(key => key.Event.Type != 0).Select(key => Invariant($"{key.Event.Type}"))));
        Console.WriteLine(Invariant($"labels: {keys.Count(key => key.Label.Length > 0)} keys, {keys.Where(key => key.Label.Length > 0).Select(key => key.Label).Distinct(StringComparer.Ordinal).Count()} distinct"));

        // The curve passes through every key (a loop shows key LoopStart where key LoopEnd would be),
        // and sampling up to 1.5 durations gives no NaN. The sums let another implementation compare
        // the whole evaluation: the trace of each rotation matrix (the same for q and −q) and x + y + z of each move.
        double worstRotation = 0, worstMove = 0, traceSum = 0, moveSum = 0;
        var samples = 0;
        var nan = 0;
        foreach (var sequence in nonEmpty)
        {
            var rotations = new Quaternion[sequence.RotationTracks];
            var moves = new Vector3[sequence.MoveTracks];
            var time = 0f;
            for (var i = 0; i < sequence.Keys.Count; i++)
            {
                if (!sequence.Loops || i <= sequence.LoopEnd)
                {
                    var shown = sequence.Loops && i == sequence.LoopEnd ? sequence.Keys[sequence.LoopStart] : sequence.Keys[i];
                    sequence.Evaluate(time, rotations, moves);
                    for (var r = 0; r < rotations.Length; r++)
                    {
                        worstRotation = Math.Max(worstRotation, 1 - Math.Abs(Quaternion.Dot(rotations[r], shown.Rotations[r])));
                    }

                    for (var m = 0; m < moves.Length; m++)
                    {
                        var difference = Vector3.Abs(moves[m] - shown.Moves[m]);
                        worstMove = Math.Max(worstMove, Math.Max(difference.X, Math.Max(difference.Y, difference.Z)));
                    }
                }

                time += sequence.Keys[i].Duration;
            }

            for (var j = 0; j <= 60; j++)
            {
                sequence.Evaluate(sequence.Duration * j / 40f, rotations, moves);
                samples++;
                var bad = false;
                foreach (var q in rotations)
                {
                    var matrix = EngineRotation.ToMatrix(q);
                    traceSum += matrix.M11 + matrix.M22 + matrix.M33;
                    bad |= !float.IsFinite(q.X + q.Y + q.Z + q.W);
                }

                foreach (var move in moves)
                {
                    moveSum += move.X + move.Y + move.Z;
                    bad |= !float.IsFinite(move.X + move.Y + move.Z);
                }

                nan += bad ? 1 : 0;
            }
        }

        Console.WriteLine(Invariant($"evaluation: at every key start the curve equals the key (max 1 - |dot| {worstRotation:0.0e+0}, max move error {worstMove:0.0e+0}); {samples} samples up to 1.5 durations, {nan} with NaN"));
        Console.WriteLine(Invariant($"sample sums: rotation matrix traces {traceSum:0.000}, moves {moveSum:0.000}"));
        AnimationListCheck(root, sets);
        return failed == 0 ? 0 : 1;
    }

    // Every non-empty cell of every list, bases merged, must name an existing sequence.
    private static void AnimationListCheck(string root, SortedDictionary<string, AnimationSet> sets)
    {
        int lists = 0, cells = 0, valid = 0;
        var bad = new List<string>();
        foreach (var path in Directory.EnumerateFiles(root, "*.xrg"))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var list = AnimationList.Load(root, name);
            lists++;
            foreach (var entry in list.Entries.Where(entry => !entry.IsEmpty))
            {
                cells++;
                if (sets.TryGetValue(entry.File, out var set) && entry.Sequence < set.Sequences.Count)
                {
                    valid++;
                }
                else
                {
                    bad.Add(Invariant($"{name} {entry.Name} {entry.File}:{entry.Sequence} ({(set is null ? "no file" : $"{set.Sequences.Count} sequences")})"));
                }
            }
        }

        Console.WriteLine(Invariant($"animation lists: {lists}, non-empty cells with bases merged {cells}, naming an existing sequence {valid}"));
        foreach (var line in bad)
        {
            Console.WriteLine("  bad cell: " + line);
        }
    }

    private static int SkeletonCheck(string root)
    {
        int models = 0, failed = 0, levels = 0, clusters = 0, withSkeleton = 0, withWeights = 0, skeletons = 0, sameAsLevel0 = 0, attachInHigherLevels = 0;
        int weightedClusters = 0, weightedVertices = 0, influences = 0;
        var nodeCounts = new SortedDictionary<int, int>();
        var attachCounts = new SortedDictionary<int, int>();
        var perVertex = new SortedDictionary<int, int>();
        var rootTracks = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var solidModels = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var solidBodies = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var solidCodes = new SortedDictionary<string, SortedDictionary<int, int>>(StringComparer.OrdinalIgnoreCase);
        var placeholders = new List<string>();
        var characters = new List<XmdModel>();
        double worstSum = 0;
        int trackIsNode = 0, noTrack = 0;
        foreach (var path in Directory.EnumerateFiles(root, "*.xmd", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (Path.GetFileName(path).StartsWith("._", StringComparison.Ordinal))
            {
                continue;
            }

            XmdModel model;
            try
            {
                model = XmdModel.Open(path, allLevels: true);
            }
            catch (InvalidDataException e)
            {
                Console.WriteLine($"FAIL {path}: {e.Message}");
                failed++;
                continue;
            }

            models++;
            levels += model.Levels.Count;
            if (model.Solids.Count > 0)
            {
                var relative = Path.GetRelativePath(root, path);
                var folder = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
                solidModels[folder] = solidModels.GetValueOrDefault(folder) + 1;
                solidBodies[folder] = solidBodies.GetValueOrDefault(folder) + model.Solids.Count;
                if (!solidCodes.TryGetValue(folder, out var codes))
                {
                    codes = [];
                    solidCodes.Add(folder, codes);
                }

                foreach (var solid in model.Solids)
                {
                    codes[solid.HitCode] = codes.GetValueOrDefault(solid.HitCode) + 1;
                }
            }

            var skeleton = model.Skeleton;
            var weighted = model.Levels.Any(level => level.Clusters.Any(cluster => cluster.BoneWeights is not null));
            withSkeleton += skeleton is null ? 0 : 1;
            withWeights += weighted ? 1 : 0;
            if (skeleton is not null)
            {
                nodeCounts[skeleton.Nodes.Count] = nodeCounts.GetValueOrDefault(skeleton.Nodes.Count) + 1;
                attachCounts[skeleton.AttachPoints.Count] = attachCounts.GetValueOrDefault(skeleton.AttachPoints.Count) + 1;
                if (skeleton.Nodes.Count > 0)
                {
                    var key = Invariant($"({skeleton.Nodes[0].RotationTrack},{skeleton.Nodes[0].MoveTrack})");
                    rootTracks[key] = rootTracks.GetValueOrDefault(key) + 1;
                }

                if (skeleton.Order.Count < skeleton.Nodes.Count)
                {
                    placeholders.Add(Invariant($"{Path.GetRelativePath(root, path)} {string.Join(',', Enumerable.Range(0, skeleton.Nodes.Count).Where(node => skeleton.TreeParent(node) < 0 && node != 0))}"));
                }

                if (weighted && Path.GetRelativePath(root, path).StartsWith("Players", StringComparison.OrdinalIgnoreCase))
                {
                    characters.Add(model);
                }
            }

            for (var l = 0; l < model.Levels.Count; l++)
            {
                var level = model.Levels[l];
                if (level.Skeleton is { } own)
                {
                    skeletons++;
                    for (var n = 0; n < own.Nodes.Count; n++)
                    {
                        trackIsNode += own.Nodes[n].RotationTrack == n ? 1 : 0;
                        noTrack += own.Nodes[n].RotationTrack < 0 ? 1 : 0;
                    }

                    if (l > 0 && skeleton is not null)
                    {
                        sameAsLevel0 += own.Nodes.SequenceEqual(skeleton.Nodes) && own.ChildIndices.SequenceEqual(skeleton.ChildIndices) ? 1 : 0;
                        attachInHigherLevels += own.AttachPoints.Count > 0 ? 1 : 0;
                    }
                }

                foreach (var cluster in level.Clusters)
                {
                    clusters++;
                    if (cluster.BoneWeights is not { } weights)
                    {
                        continue;
                    }

                    weightedClusters++;
                    weightedVertices += weights.First.Length;
                    influences += weights.Nodes.Length;
                    for (var v = 0; v < weights.First.Length; v++)
                    {
                        perVertex[weights.Count[v]] = perVertex.GetValueOrDefault(weights.Count[v]) + 1;
                        var sum = 0.0;
                        for (var k = weights.First[v]; k < weights.First[v] + weights.Count[v]; k++)
                        {
                            sum += weights.Weights[k];
                            if (skeleton is null || weights.Nodes[k] >= skeleton.Nodes.Count)
                            {
                                Console.WriteLine($"FAIL {path}: a weight names node {weights.Nodes[k]}");
                                failed++;
                            }
                        }

                        worstSum = Math.Max(worstSum, Math.Abs(sum - 1));
                    }
                }
            }

        }

        Console.WriteLine(Invariant($"{models} models, {levels} levels of detail, {clusters} clusters, failed {failed}"));
        Console.WriteLine(Invariant($"skeleton in level 0: {withSkeleton}; bone weights: {withWeights}; SKELETON directories in all levels: {skeletons}, in higher levels equal to level 0: {sameAsLevel0} (with attach points: {attachInHigherLevels})"));
        Console.WriteLine("nodes per skeleton: " + string.Join(", ", nodeCounts.Select(pair => Invariant($"{pair.Key}: {pair.Value}"))));
        Console.WriteLine("attach points per skeleton: " + string.Join(", ", attachCounts.Select(pair => Invariant($"{pair.Key}: {pair.Value}"))));
        Console.WriteLine("root (rotation, move) tracks: " + string.Join(", ", rootTracks.Select(pair => Invariant($"{pair.Key} {pair.Value}"))));
        Console.WriteLine(Invariant($"nodes whose rotation track is their index: {trackIsNode}, without a rotation track: {noTrack}"));
        Console.WriteLine(Invariant($"skeletons with nodes never reached from node 0: {placeholders.Count}: {string.Join("; ", placeholders)}"));
        Console.WriteLine(Invariant($"weighted clusters: {weightedClusters}, vertices {weightedVertices}, influences {influences}; per vertex: {string.Join(", ", perVertex.Select(pair => Invariant($"{pair.Key}: {pair.Value}")))}"));
        Console.WriteLine(Invariant($"weights after the engine's normalization: max |sum - 1| {worstSum:0.0e+0}"));
        foreach (var (folder, count) in solidModels)
        {
            Console.WriteLine(Invariant($"solids in {folder}: {count} models, {solidBodies[folder]} bodies; hit codes: {string.Join(", ", solidCodes[folder].Select(pair => $"{pair.Key}: {pair.Value}"))}"));
        }

        // Rest pose: every node matrix is the identity and skinning leaves the bind pose in place.
        // Posed with random rotations and moves: a node without a move track keeps its centre where
        // its parent's matrix puts it (it turns about its centre).
        double worstMatrix = 0, worstPosition = 0, worstNormal = 0, worstCentre = 0;
        var random = new Random(1);
        foreach (var model in characters)
        {
            var skeleton = model.Skeleton!;
            var pose = new SkeletonPose(skeleton);
            pose.Evaluate([], Matrix4x4.Identity);
            foreach (var index in skeleton.Order)
            {
                worstMatrix = Math.Max(worstMatrix, MaxDifference(pose.Matrices[index], Matrix4x4.Identity));
            }

            foreach (var cluster in model.Levels.SelectMany(level => level.Clusters))
            {
                var positions = new Vector3[cluster.Positions.Length];
                var normals = new Vector3[cluster.Positions.Length];
                Skinning.Transform(cluster, pose.Matrices, positions, normals);
                for (var v = 0; v < positions.Length; v++)
                {
                    worstPosition = Math.Max(worstPosition, (positions[v] - cluster.Positions[v]).Length());
                    worstNormal = Math.Max(worstNormal, (normals[v] - cluster.Normals[v]).Length());
                }
            }

            for (var r = 0; r < pose.Rotations.Length; r++)
            {
                var axis = Vector3.Normalize(new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f));
                pose.Rotations[r] = Quaternion.CreateFromAxisAngle(axis, (random.NextSingle() - 0.5f) * 1.2f);
            }

            for (var m = 0; m < pose.Moves.Length; m++)
            {
                pose.Moves[m] = new Vector3((random.NextSingle() - 0.5f) * 100, (random.NextSingle() - 0.5f) * 100, (random.NextSingle() - 0.5f) * 10);
            }

            pose.UpdateMatrices();
            foreach (var index in skeleton.Order.Skip(1))
            {
                var node = skeleton.Nodes[index];
                if (node.MoveTrack < 0)
                {
                    var own = Vector3.Transform(node.Center, pose.Matrices[index]);
                    var viaParent = Vector3.Transform(node.Center, pose.Matrices[skeleton.TreeParent(index)]);
                    worstCentre = Math.Max(worstCentre, (own - viaParent).Length());
                }
            }
        }

        Console.WriteLine(Invariant($"rest pose of {characters.Count} skinned characters: max |B - I| {worstMatrix:0.0e+0}, max vertex shift {worstPosition:0.0e+0}, max normal change {worstNormal:0.0e+0}"));
        Console.WriteLine(Invariant($"posed at random: a node's centre follows its parent within {worstCentre:0.0e+0}"));
        return failed == 0 ? 0 : 1;
    }

    private static double MaxDifference(in Matrix4x4 a, in Matrix4x4 b)
    {
        var worst = 0.0;
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
            {
                worst = Math.Max(worst, Math.Abs(a[row, column] - b[row, column]));
            }
        }

        return worst;
    }

    private static string Counts(IEnumerable<string> values) =>
        string.Join(", ", values.GroupBy(value => value, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => Invariant($"{group.Key} {group.Count()}")));
}
