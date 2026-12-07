// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/Data/LevelSolver.cs                             │
// │ Headless-симулятор уровня (без визуала/анимаций/MonoBehaviour).      │
// │ Используется LevelGeneratorWindow для калибровки количества звёзд:  │
// │ прогоняет уровень «жадным ботом» по заданной очереди инструментов    │
// │ и определяет минимальное число игл, за которое уровень проходится.  │
// │                                                                      │
// │ БУСТ-В-НАГРАДУ (за большую уничтоженную группу) теперь ДЕТЕРМИНИРОВАН:│
// │ тип буста читается из предрассчитанной LevelData.boostSpawnQueues     │
// │ (генерируется один раз в LevelGeneratorWindow, случайно, но фиксируется│
// │ в asset-е) — решатель использует СВОЮ независимую копию головы этой   │
// │ очереди (как и для ColumnRefillQueue), не трогая реальную игровую.    │
// │ Решатель корректно ставит буст-ячейку нужного типа/цвета/позиции на  │
// │ доску — она участвует в дальнейших флуд-филлах и целях как обычно.   │
// │                                                                      │
// │ Активация буста краской (бомба 3×3, ряд, столбец, весь цвет)         │
// │ симулируется так же, как GridManager.ApplyPaint/PaintBoostArea.      │
// │                                                                      │
// │ Выбор хода: краска — ход, максимизирующий оценку доски (сумма        │
// │ квадратов «полезных» размеров групп нужных цветов, с потолком по     │
// │ остатку цели), игла — максимальный прогресс по целям. Уровень        │
// │ прогоняется несколько раз со случайным выбором среди почти лучших    │
// │ ходов, берётся лучший результат. Это всё ещё эвристика, а не         │
// │ доказанный минимум — человек может найти путь короче.               │
// └──────────────────────────────────────────────────────────────────────┘

using System.Collections.Generic;

/// <summary>
/// Статический решатель уровня. Не привязан к Unity-сцене — работает
/// напрямую с данными LevelData/GameConfig, поэтому его можно вызывать
/// как из редакторских инструментов, так и (в будущем) из тестов.
/// </summary>
public static class LevelSolver
{
    public struct Result
    {
        /// <summary>Удалось ли пройти уровень (выполнить все цели) до конца переданной очереди.</summary>
        public bool success;
        /// <summary>Сколько игл потребовалось, чтобы выполнить все цели (валидно только если success == true).</summary>
        public int needlesUsed;
        /// <summary>В лучшей партии кончилась очередь пополнения какого-то столбца — дальше игра берёт
        /// случайные цвета, и уровень перестаёт быть детерминированным (оптимум/звёзды могут не совпасть).</summary>
        public bool refillExhausted;
    }

    /// <summary>
    /// Прогоняет уровень «жадным ботом» по переданной очереди инструментов.
    /// Очередь передаётся отдельным параметром (а не берётся из levelData.toolQueue),
    /// чтобы LevelGeneratorWindow мог решать ЕЩЁ не обрезанную, заведомо большую очередь.
    /// </summary>
    // Партии чередуют две стратегии краски (см. PaintStrategy); первые две — чисто жадные.
    private const int    RUNS        = 48;
    /// <summary>Для экспериментов/стенда: если > 0 — столько партий вместо RUNS.</summary>
    public static int RunsOverride = 0;
    private const double EXPLORE_P   = 0.35; // вероятность выбрать не лучший, а один из топ-3 ходов
    private const int    EXPLORE_TOP = 3;

    private enum PaintStrategy
    {
        BoardScore, // максимум суммы квадратов полезных размеров групп нужных цветов
        MaxMerge,   // максимум размера группы, получившейся из кликнутой (наращиваем одно большое пятно)
    }

    public static Result Solve(LevelData levelData, GameConfig config, List<ToolEntry> queue,
                               List<string> trace = null)
    {
        var best = new Result { success = false, needlesUsed = int.MaxValue };
        int bestRun = -1;

        int runs = RunsOverride > 0 ? RunsOverride : RUNS;
        for (int run = 0; run < runs; run++)
        {
            var sim = MakeSim(levelData, config, run);
            int needlesUsed = PlayOnce(sim, queue, best.success ? best.needlesUsed : int.MaxValue);

            if (sim.AllGoalsDone() && needlesUsed < best.needlesUsed)
            {
                best = new Result { success = true, needlesUsed = needlesUsed, refillExhausted = sim.RefillExhausted };
                bestRun = run;
            }
        }

        // Лучевой поиск — находит решения, до которых жадные партии не добираются
        List<(int col, int row)> beamMoves = null;
        if (BeamEnabled)
        {
            var beam = BeamSearch(levelData, config, queue, best.success ? best.needlesUsed : int.MaxValue,
                                  out beamMoves, out bool beamRefill);
            if (beam >= 0 && beam < best.needlesUsed)
                best = new Result { success = true, needlesUsed = beam, refillExhausted = beamRefill };
            else beamMoves = null;
        }

        // Повтор лучшей партии с записью ходов — партии детерминированы зерном
        if (trace != null && beamMoves != null)
        {
            var sim = MakeSim(levelData, config, 0);
            sim.Log = trace;
            PlayOnce(sim, queue, int.MaxValue, beamMoves);
        }
        else if (trace != null && bestRun >= 0)
        {
            var sim = MakeSim(levelData, config, bestRun);
            sim.Log = trace;
            PlayOnce(sim, queue, int.MaxValue);
        }

        if (!best.success) best.needlesUsed = 0;
        return best;
    }

    // ═════════════════════════════════════════════════════════════════════
    // ЛУЧЕВОЙ ПОИСК: параллельно ведём BEAM_WIDTH лучших позиций; на каждом инструменте очереди
    // каждая порождает до BEAM_TOP_K продолжений, оставляем лучшие (одинаковые позиции — один раз).
    // ═════════════════════════════════════════════════════════════════════

    public static bool BeamEnabled   = true;
    public static int  BeamWidth     = 24;
    public static int  BeamTopK      = 4;
    private const int  BEAM_BIRD_WEIGHT     = 12;  // одна птичка ≈ 12 шариков цели
    public  static long BEAM_BLOB_WEIGHT    = 6000;  // крупный ком любого цвета (доля от наибольшего остатка цели)
    private const long BEAM_PROGRESS_WEIGHT = 1000000; // одна незакрытая цель перевешивает всё остальное

    private class BeamNode
    {
        public SimState sim;
        public int      needles;
        public BeamNode parent;
        public int      col = -1, row = -1; // ход на этом шаге (-1 — инструмент ушёл впустую)
        public long     eval;
    }

    /// <summary>Возвращает число игл лучшего найденного решения или -1; moves — клики по шагам очереди.</summary>
    private static int BeamSearch(LevelData levelData, GameConfig config, List<ToolEntry> queue, int bound,
                                  out List<(int col, int row)> moves, out bool refillExhausted)
    {
        moves = null; refillExhausted = false;
        var root = new BeamNode { sim = MakeSim(levelData, config, 0) };
        var beam = new List<BeamNode> { root };
        var seen = new HashSet<ulong>();
        var next = new List<BeamNode>();

        for (int step = 0; step < queue.Count; step++)
        {
            var tool = queue[step];
            next.Clear(); seen.Clear();

            foreach (var node in beam)
            {
                if (node.needles >= bound) continue; // уже не лучше известного

                if (tool.toolType == ToolType.Paint)
                {
                    var merge = new List<long>();
                    var cands = node.sim.PaintCandidates(tool.colorIndex, merge);
                    if (cands.Count == 0) { AddChild(next, seen, node, node.sim, -1, -1, 0); continue; }
                    // кандидаты: лучшие по оценке доски + лучшие по размеру получившегося кома
                    var idx = new List<int>();
                    for (int i = 0; i < cands.Count; i++) idx.Add(i);
                    var pick = new HashSet<int>();
                    idx.Sort((a, b) => cands[b].score.CompareTo(cands[a].score));
                    for (int i = 0; i < idx.Count && i < BeamTopK; i++) pick.Add(idx[i]);
                    idx.Sort((a, b) => merge[b].CompareTo(merge[a]));
                    for (int i = 0; i < idx.Count && i < BeamTopK; i++) pick.Add(idx[i]);
                    foreach (int i in pick)
                    {
                        var (g, c, r) = cands[i].move;
                        var s = node.sim.Clone();
                        s.ApplyPaintAt(s.GroupAt(g[0].col, g[0].row), tool.colorIndex, c, r);
                        AddChild(next, seen, node, s, c, r, 0);
                    }
                }
                else if (tool.toolType == ToolType.Needle)
                {
                    var cands = node.sim.NeedleCandidates();
                    if (cands.Count == 0) { AddChild(next, seen, node, node.sim, -1, -1, 0); continue; }
                    cands.Sort((a, b) => b.score.CompareTo(a.score));
                    for (int i = 0; i < cands.Count && i < BeamTopK; i++)
                    {
                        var g = cands[i].move;
                        var s = node.sim.Clone();
                        s.ApplyNeedleGroup(s.GroupAt(g[0].col, g[0].row));
                        AddChild(next, seen, node, s, g[0].col, g[0].row, 1);
                    }
                }
                else AddChild(next, seen, node, node.sim, -1, -1, 0);
            }

            if (next.Count == 0) return -1;

            // Решение найдено — берём с наименьшим числом игл
            BeamNode done = null;
            foreach (var n in next)
                if (n.sim.AllGoalsDone() && (done == null || n.needles < done.needles)) done = n;
            if (done != null)
            {
                moves = new List<(int, int)>();
                for (var n = done; n.parent != null; n = n.parent) moves.Add((n.col, n.row));
                moves.Reverse();
                refillExhausted = done.sim.RefillExhausted;
                return done.needles;
            }

            next.Sort((a, b) => b.eval.CompareTo(a.eval));
            if (next.Count > BeamWidth) next.RemoveRange(BeamWidth, next.Count - BeamWidth);
            (beam, next) = (next, beam);
        }
        return -1;
    }

    private static void AddChild(List<BeamNode> next, HashSet<ulong> seen, BeamNode parent, SimState sim,
                                 int col, int row, int needleInc)
    {
        if (!seen.Add(sim.Fingerprint())) return;
        next.Add(new BeamNode
        {
            sim = sim, parent = parent, col = col, row = row,
            needles = parent.needles + needleInc, eval = sim.BeamEval(),
        });
    }

    private static SimState MakeSim(LevelData levelData, GameConfig config, int run)
    {
        var rng      = new System.Random(run * 7919 + 17);
        var strategy = run % 2 == 0 ? PaintStrategy.BoardScore : PaintStrategy.MaxMerge;
        return new SimState(levelData, config, rng, run < 2 ? 0.0 : EXPLORE_P, strategy);
    }

    /// <summary>Одна партия. Прерывается досрочно, если уже не может побить лучший результат.</summary>
    private static int PlayOnce(SimState sim, List<ToolEntry> queue, int bestSoFar,
                                List<(int col, int row)> forcedMoves = null)
    {
        int needlesUsed = 0;
        int step = 0;
        foreach (var tool in queue)
        {
            if (sim.AllGoalsDone()) break;
            if (needlesUsed >= bestSoFar) break;
            if (forcedMoves != null && step >= forcedMoves.Count) break;
            step++;
            sim.Log?.Add($"{step}. ");

            if (forcedMoves != null)
            {
                // Повтор записанной партии лучевого поиска
                var (fc, fr) = forcedMoves[step - 1];
                if (fc < 0) sim.Log?.Add("—");
                else if (tool.toolType == ToolType.Paint)
                    sim.ApplyPaintAt(sim.GroupAt(fc, fr), tool.colorIndex, fc, fr);
                else if (tool.toolType == ToolType.Needle)
                {
                    sim.ApplyNeedleGroup(sim.GroupAt(fc, fr));
                    needlesUsed++;
                }
            }
            else switch (tool.toolType)
            {
                case ToolType.Paint:
                    sim.ApplyBestPaint(tool.colorIndex);
                    break;
                case ToolType.Needle:
                    if (sim.ApplyBestNeedle()) needlesUsed++;
                    break;
                // ToolType.Boost пока не встречается в сгенерированных уровнях — пропускаем.
            }
            if (sim.Log != null)
            {
                // склеиваем номер шага с описанием хода, добавляем остаток целей
                int n = sim.Log.Count;
                if (n >= 2 && sim.Log[n - 2].EndsWith(". ")) { sim.Log[n - 2] += sim.Log[n - 1]; sim.Log.RemoveAt(n - 1); }
                sim.Log[sim.Log.Count - 1] += $"   | осталось: {sim.GoalsLeft()}";
            }
        }
        return needlesUsed;
    }

    // ═════════════════════════════════════════════════════════════════════
    // ВНУТРЕННЕЕ СОСТОЯНИЕ СИМУЛЯЦИИ
    // ═════════════════════════════════════════════════════════════════════

    private class SimState
    {
        private readonly BallCell[,]            _grid;
        private readonly int                    _cols;
        private readonly int                    _rows;
        private readonly GravityDirection       _gravity;
        private readonly IndestructibleFillMode _fillMode;
        private readonly GameConfig             _config;

        private readonly int[][] _refillCells; // независимая копия кодов — не трогаем реальные ColumnRefillQueue
        private readonly int[]   _refillHead;

        private readonly int _levelNumber;
        // Независимая копия предрассчитанных очередей бустов — не трогаем реальные BoostPoolQueue._head
        private readonly List<BoostType>[] _boostQueueTypes;
        private readonly BoostType[][]     _boostQueueSeq;
        private readonly int[]             _boostQueueHead;

        private readonly Dictionary<int, int> _goalProgress = new Dictionary<int, int>();
        private readonly HashSet<int>         _targetColors = new HashSet<int>();

        private readonly System.Random _rng;
        private readonly double        _exploreP;
        private readonly PaintStrategy _strategy;

        // Буферы для быстрой оценки доски без аллокаций
        private readonly int[,]              _stamp;
        private int                          _stampId;
        private readonly Stack<(int, int)>   _stack = new Stack<(int, int)>();
        private readonly int[]               _birdRowCache;
        private readonly bool[,]             _fog; // туман по клеткам (копия GridManager): шарики серые, в группы не входят

        public SimState(LevelData levelData, GameConfig config, System.Random rng, double exploreP,
                        PaintStrategy strategy)
        {
            _rng         = rng;
            _exploreP    = exploreP;
            _strategy    = strategy;
            _config      = config;
            _gravity     = levelData.GetGravity(config);
            _fillMode    = levelData.GetFillMode(config);
            _cols        = levelData.columns > 0 ? levelData.columns : config.targetColumns;
            _rows        = levelData.rows    > 0 ? levelData.rows    : config.rows;
            _levelNumber = levelData.levelNumber;

            foreach (var goal in levelData.goals)
            {
                _goalProgress[goal.colorIndex] = goal.count;
                if (goal.colorIndex != GameConfig.GOAL_BIRD) // птички — не цвет
                    _targetColors.Add(goal.colorIndex);
            }

            _stamp = new int[_cols, _rows];
            _birdRowCache = new int[_cols];
            _fog = new bool[_cols, _rows];
            for (int c = 0; c < _cols; c++)
                for (int r = 0; r < _rows; r++)
                    _fog[c, r] = levelData.IsFogged(c, r);

            _grid = new BallCell[_cols, _rows];
            for (int c = 0; c < _cols; c++)
            for (int r = 0; r < _rows; r++)
            {
                var cell = BallCell.FromCode(levelData.GetCell(c, r));
                if ((cell.IsBall || cell.IsBoost) && _targetColors.Contains(cell.colorIndex))
                    cell.isTarget = true;
                _grid[c, r] = cell;
            }

            _refillCells = new int[_cols][];
            _refillHead  = new int[_cols];
            for (int c = 0; c < _cols; c++)
                _refillCells[c] = c < levelData.refillQueues.Count
                    ? (int[])levelData.refillQueues[c].cells.Clone()
                    : new int[0];

            int qCount = levelData.boostSpawnQueues?.Count ?? 0;
            _boostQueueTypes = new List<BoostType>[qCount];
            _boostQueueSeq   = new BoostType[qCount][];
            _boostQueueHead  = new int[qCount];
            for (int i = 0; i < qCount; i++)
            {
                var q = levelData.boostSpawnQueues[i];
                _boostQueueTypes[i] = new List<BoostType>(q.poolTypes);
                _boostQueueSeq[i]   = q.sequence.ToArray();
                _boostQueueHead[i]  = 0;
            }
        }

        /// <summary>Если не null — сюда пишутся ходы партии (для проверки решения человеком).</summary>
        public List<string> Log;

        /// <summary>Хотя бы в одном столбце кончилась очередь пополнения.</summary>
        public bool RefillExhausted { get; private set; }

        public static string ColorName(int ci) => ci switch
        {
            0 => "красная", 1 => "синяя", 2 => "зелёная", 3 => "жёлтая", 4 => "фиолетовая", _ => ci.ToString(),
        };

        public string GoalsLeft()
        {
            var parts = new List<string>();
            foreach (var kv in _goalProgress)
                parts.Add(kv.Key == GameConfig.GOAL_BIRD ? $"птички {kv.Value}" : $"{ColorName(kv.Key)} {kv.Value}");
            return string.Join(", ", parts);
        }

        public bool AllGoalsDone()
        {
            foreach (var kv in _goalProgress)
                if (kv.Value > 0) return false;
            return true;
        }

        // ── Флуд-филл (копия GridManager.FloodFill, без view) ──────────────

        private List<(int col, int row)> FloodFill(int col, int row)
        {
            var result = new List<(int, int)>();
            if (!InBounds(col, row)) return result;

            var origin = _grid[col, row];
            if (!origin.IsFloodFillable || _fog[col, row]) return result;

            var visited = new bool[_cols, _rows];
            var queue   = new Queue<(int, int)>();
            queue.Enqueue((col, row));
            visited[col, row] = true;

            while (queue.Count > 0)
            {
                var (c, r) = queue.Dequeue();
                result.Add((c, r));
                TryEnqueue(c - 1, r, origin, visited, queue);
                TryEnqueue(c + 1, r, origin, visited, queue);
                TryEnqueue(c, r - 1, origin, visited, queue);
                TryEnqueue(c, r + 1, origin, visited, queue);
            }
            return result;
        }

        private void TryEnqueue(int c, int r, BallCell origin, bool[,] visited, Queue<(int, int)> queue)
        {
            if (!InBounds(c, r) || visited[c, r]) return;
            var n = _grid[c, r];
            if (n == null || n.IsIndestructible || n.IsEmpty || _fog[c, r]) return;
            if (!n.SameColor(origin)) return;
            visited[c, r] = true;
            queue.Enqueue((c, r));
        }

        private bool InBounds(int c, int r) => c >= 0 && c < _cols && r >= 0 && r < _rows;

        private List<List<(int col, int row)>> AllGroups()
        {
            var visited = new bool[_cols, _rows];
            var groups  = new List<List<(int, int)>>();

            for (int c = 0; c < _cols; c++)
            for (int r = 0; r < _rows; r++)
            {
                if (visited[c, r]) continue;
                var cell = _grid[c, r];
                if (cell == null || !cell.IsFloodFillable || _fog[c, r]) continue;

                var group = FloodFill(c, r);
                foreach (var (gc, gr) in group) visited[gc, gr] = true;
                groups.Add(group);
            }
            return groups;
        }

        // ── ИГЛА: группа с максимальным прогрессом по целям (сколько шариков реально засчитается,
        //    с потолком по остатку цели). Если ни одна группа ничего не даёт — самая большая
        //    (чтобы вскрыть доску и дать шанс нужному цвету появиться через пополнение). ──

        /// <summary>Все возможные уколы иглой с оценкой (несортированные).</summary>
        public List<(List<(int col, int row)> move, long score)> NeedleCandidates()
        {
            var groups = AllGroups();
            var candidates = new List<(List<(int col, int row)> group, long score)>();
            foreach (var g in groups)
            {
                var cell = _grid[g[0].col, g[0].row];
                if (!cell.IsDestructible) continue;
                int progress = _goalProgress.TryGetValue(cell.colorIndex, out int rem) && rem > 0
                    ? System.Math.Min(g.Count, rem) : 0;
                progress += BirdLiftScore(g);
                // прогресс — главный критерий, размер — вторичный
                candidates.Add((g, (long)progress * 1000 + g.Count));
            }
            return candidates;
        }

        public bool ApplyBestNeedle()
        {
            var candidates = NeedleCandidates();
            if (candidates.Count == 0) return false;
            ApplyNeedleGroup(PickMove(candidates));
            return true;
        }

        /// <summary>Группа для укола по клетке клика (для повтора записанной партии).</summary>
        public List<(int col, int row)> GroupAt(int col, int row) => FloodFill(col, row);

        /// <summary>Лопнуть группу best (best[0] — клетка клика): туман, цели, буст-награда, гравитация, птички.</summary>
        public void ApplyNeedleGroup(List<(int col, int row)> best)
        {
            int groupSize        = best.Count;
            int fallbackColor    = _grid[best[0].col, best[0].row].colorIndex;
            // Клик — best[0] (первая клетка флуд-филла); буст всегда в клетке клика (как GridManager)
            var (bc, br)         = best[0];
            Log?.Add($"Игла → столбец {best[0].col + 1}, строка {best[0].row + 1} " +
                     $"(группа {groupSize}, цвет {ColorName(fallbackColor)})");

            // Как GridManager.ApplyNeedle: лопнутая группа разгоняет туман с соседних клеток
            var fogScratch = new List<CellChange>();
            foreach (var (fc, fr) in best)
            {
                RevealFog(fc - 1, fr, fogScratch); RevealFog(fc + 1, fr, fogScratch);
                RevealFog(fc, fr - 1, fogScratch); RevealFog(fc, fr + 1, fogScratch);
            }

            DestroyGroup(best);

            // Буст-в-награду — как в GridManager: позиция = клетка группы, цвет = сосед сверху/справа/слева,
            // тип — детерминированно из предрассчитанной очереди уровня (не RNG).
            BoostType boostToSpawn = DequeueBoostType(groupSize);
            if (boostToSpawn != BoostType.None && _grid[bc, br].IsEmpty)
            {
                int boostColor = GetBoostColorFromNeighbors(bc, br, fallbackColor);
                var boostCell  = new BallCell(CellType.Boost, boostColor, boostToSpawn)
                {
                    isTarget = _targetColors.Contains(boostColor),
                    freshBoost = true, // птичка пройдёт насквозь при ближайшем всплытии
                };
                _grid[bc, br] = boostCell;
            }

            ApplyGravityAndRefill();
            // Как GridManager.ReleaseBirdsAtTop: птички на верхней строке улетают, остальное всплывает
            while (ReleaseBirdsAtTop()) ApplyGravityAndRefill();
            for (int c = 0; c < _cols; c++)
                for (int r = 0; r < _rows; r++) _grid[c, r].freshBoost = false;
        }

        // ── ПТИЧКИ ──────────────────────────────────────────────────────────

        private const int BIRD_LIFT_WEIGHT = 2; // одна клетка подъёма птички ≈ 2 шарика цели
        private const int BIRD_EXIT_BONUS  = 6; // птичка вылетает этим ходом

        /// <summary>Копия GridManager.LetBirdsPassFreshBoosts: птичка сразу под НОВЫМ бустом проходит его насквозь.</summary>
        private static void LetBirdsPassFreshBoosts(List<BallCell> items)
        {
            for (int i = 1; i < items.Count; i++)
            {
                int j = i;
                while (j > 0 && items[j].IsBird && items[j - 1].IsBoost && items[j - 1].freshBoost)
                {
                    (items[j - 1], items[j]) = (items[j], items[j - 1]);
                    j--;
                }
            }
        }

        private int BirdsRemaining =>
            _goalProgress.TryGetValue(GameConfig.GOAL_BIRD, out int b) ? b : 0;

        /// <summary>Строка самой верхней птички в столбце, -1 если птичек нет.</summary>
        private int BirdRow(int col)
        {
            for (int r = 0; r < _rows; r++) if (_grid[col, r].IsBird) return r;
            return -1;
        }

        /// <summary>
        /// Ценность иглы для птичек: сколько клеток над птичками освободит группа
        /// (на столько птичка поднимется) + бонус, если птичка вылетит. Блоки над птичкой —
        /// клетки выше блока не помогают (в SplitColumn птичка через блок не пройдёт).
        /// </summary>
        private int BirdLiftScore(List<(int col, int row)> group)
        {
            if (BirdsRemaining <= 0) return 0;
            int score = 0;
            var perCol = new Dictionary<int, int>();
            foreach (var (c, r) in group)
            {
                int br = BirdRow(c);
                if (br <= 0 || r >= br) continue;
                bool blocked = false;
                for (int y = r + 1; y < br; y++) if (_grid[c, y].IsIndestructible) { blocked = true; break; }
                if (blocked && _fillMode != IndestructibleFillMode.FlowThrough) continue;
                perCol[c] = perCol.TryGetValue(c, out int v) ? v + 1 : 1;
            }
            foreach (var kv in perCol)
            {
                score += kv.Value * BIRD_LIFT_WEIGHT;
                if (kv.Value >= BirdRow(kv.Key)) score += BIRD_EXIT_BONUS;
            }
            return score;
        }

        /// <summary>Птички в верхней строке улетают и засчитываются. true — если хоть одна улетела.</summary>
        private bool ReleaseBirdsAtTop()
        {
            bool any = false;
            for (int c = 0; c < _cols; c++)
            {
                if (!_grid[c, 0].IsBird) continue;
                _grid[c, 0] = BallCell.Empty();
                any = true;
                if (_goalProgress.TryGetValue(GameConfig.GOAL_BIRD, out int rem) && rem > 0)
                    _goalProgress[GameConfig.GOAL_BIRD] = rem - 1;
            }
            return any;
        }

        /// <summary>Копия GameConfig/LevelData boost-lookup, но с собственной независимой головой очереди.</summary>
        private BoostType DequeueBoostType(int groupSize)
        {
            var pool = _config.GetEligibleBoostTypes(groupSize, _levelNumber);
            if (pool.Count == 0) return BoostType.None;
            if (pool.Count == 1) return pool[0];

            for (int i = 0; i < _boostQueueTypes.Length; i++)
            {
                if (!PoolsMatch(_boostQueueTypes[i], pool)) continue;
                var seq = _boostQueueSeq[i];
                if (seq.Length == 0) return pool[0];
                int head = _boostQueueHead[i];
                if (head >= seq.Length) head = 0;
                _boostQueueHead[i] = head + 1;
                return seq[head];
            }
            return pool[0]; // нет предрассчитанной очереди для этого набора — детерминированный запасной вариант
        }

        private static bool PoolsMatch(List<BoostType> a, List<BoostType> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>Копия GridManager.GetBoostColorFromNeighbors — цвет шарика снизу (мимо пустот и птичек), иначе сверху/справа/слева.</summary>
        private int GetBoostColorFromNeighbors(int col, int row, int fallbackColorIndex)
        {
            for (int r = row + 1; r < _rows; r++)
            {
                var cell = _grid[col, r];
                if (cell == null) break;
                if (cell.IsIndestructible && _fillMode != IndestructibleFillMode.FlowThrough) break;
                if (cell.IsBall || cell.IsBoost) return cell.colorIndex;
            }

            for (int r = row - 1; r >= 0; r--)
            {
                var cell = _grid[col, r];
                if (cell == null || cell.IsIndestructible) break;
                if (cell.IsBall || cell.IsBoost) return cell.colorIndex;
            }
            if (InBounds(col + 1, row))
            {
                var right = _grid[col + 1, row];
                if (right != null && (right.IsBall || right.IsBoost)) return right.colorIndex;
            }
            if (InBounds(col - 1, row))
            {
                var left = _grid[col - 1, row];
                if (left != null && (left.IsBall || left.IsBoost)) return left.colorIndex;
            }
            return fallbackColorIndex;
        }

        private void DestroyGroup(List<(int col, int row)> group)
        {
            foreach (var (c, r) in group)
            {
                var cell = _grid[c, r];
                if (_goalProgress.TryGetValue(cell.colorIndex, out int rem) && rem > 0)
                {
                    rem--;
                    _goalProgress[cell.colorIndex] = rem;
                    if (rem == 0) _targetColors.Remove(cell.colorIndex);
                }
                _grid[c, r] = BallCell.Empty();
            }
        }

        // ── КРАСКА: цвет задан инструментом (ToolEntry.colorIndex). Каждый возможный клик
        //    пробуется на доске (со срабатыванием бустов) и оценивается BoardScore, потом
        //    откатывается. Так нецелевая краска не разрушает уже собранные целевые группы,
        //    а целевая наращивает самую полезную. ──

        public void ApplyBestPaint(int newColorIndex)
        {
            var candidates = PaintCandidates(newColorIndex);
            if (candidates.Count == 0) { Log?.Add($"Краска {ColorName(newColorIndex)} — некуда"); return; }
            var best = PickMove(candidates);
            ApplyPaintAt(best.group, newColorIndex, best.col, best.row);
        }

        /// <summary>Перекрасить группу кликом в (col,row) — с записью хода в Log.</summary>
        public void ApplyPaintAt(List<(int col, int row)> group, int newColorIndex, int col, int row)
        {
            Log?.Add($"Краска {ColorName(newColorIndex)} → столбец {col + 1}, строка {row + 1} " +
                     $"(группа {group.Count}, была {ColorName(_grid[col, row].colorIndex)}" +
                     $"{(_grid[col, row].IsBoost ? ", буст " + _grid[col, row].boostType : "")})");
            ApplyPaintMove(group, newColorIndex, col, row);
        }

        /// <summary>Все возможные клики краской с оценкой доски после хода (несортированные).</summary>
        /// <param name="mergeOut">Если задан — сюда параллельно пишется размер группы, получившейся из кликнутой.</param>
        public List<((List<(int col, int row)> group, int col, int row) move, long score)> PaintCandidates(
            int newColorIndex, List<long> mergeOut = null)
        {
            var candidates = new List<((List<(int col, int row)> group, int col, int row) move, long score)>();

            foreach (var g in AllGroups())
            {
                var cell = _grid[g[0].col, g[0].row];
                if (cell == null || (!cell.IsBall && !cell.IsBoost)) continue;
                if (cell.colorIndex == newColorIndex) continue; // как в игре — клик по тому же цвету не тратит ход

                // Клик по бусту внутри группы — лучший вариант (в режиме DirectClick только так он и сработает)
                var click = g[0];
                foreach (var cr in g)
                    if (_grid[cr.col, cr.row].IsBoost) { click = cr; break; }

                var changes = ApplyPaintMove(g, newColorIndex, click.col, click.row);
                long score  = _strategy == PaintStrategy.BoardScore
                    ? BoardScore()
                    : FloodFill(click.col, click.row).Count;
                int revealed = 0;
                foreach (var ch in changes) if (ch.isFog) revealed++;
                if (mergeOut != null) mergeOut.Add(FloodFill(click.col, click.row).Count * 1000L + revealed);
                score += revealed * (_strategy == PaintStrategy.BoardScore ? 25 : 1);
                Undo(changes);

                // При равной оценке — меньшая группа (меньше ломаем доску)
                candidates.Add(((g, click.col, click.row), score * 1000 - g.Count));
            }
            return candidates;
        }

        // ── Для лучевого поиска: копия состояния, оценка, отпечаток ─────────

        /// <summary>Глубокая копия партии (без Log). Ходы выбираются извне, rng не используется.</summary>
        public SimState Clone() => new SimState(this);

        private SimState(SimState o)
        {
            _cols = o._cols; _rows = o._rows; _gravity = o._gravity; _fillMode = o._fillMode; _config = o._config;
            _levelNumber = o._levelNumber;
            _refillCells = o._refillCells;               // только чтение — общие
            _refillHead  = (int[])o._refillHead.Clone();
            _boostQueueTypes = o._boostQueueTypes;       // только чтение — общие
            _boostQueueSeq   = o._boostQueueSeq;
            _boostQueueHead  = (int[])o._boostQueueHead.Clone();
            _goalProgress = new Dictionary<int, int>(o._goalProgress);
            _targetColors = new HashSet<int>(o._targetColors);
            _rng = o._rng; _exploreP = 0; _strategy = o._strategy;
            _stamp = new int[_cols, _rows];
            _birdRowCache = new int[_cols];
            _fog  = (bool[,])o._fog.Clone();
            _grid = new BallCell[_cols, _rows];
            for (int c = 0; c < _cols; c++)
            for (int r = 0; r < _rows; r++)
            {
                var s = o._grid[c, r];
                _grid[c, r] = new BallCell
                {
                    cellType = s.cellType, colorIndex = s.colorIndex, boostType = s.boostType,
                    isTarget = s.isTarget, freshBoost = s.freshBoost,
                };
            }
            RefillExhausted = o.RefillExhausted;
        }

        /// <summary>Сколько ещё осталось собрать (птичка — как несколько шариков).</summary>
        public int RemainingWeighted()
        {
            int sum = 0;
            foreach (var kv in _goalProgress)
                if (kv.Value > 0) sum += kv.Key == GameConfig.GOAL_BIRD ? kv.Value * BEAM_BIRD_WEIGHT : kv.Value;
            return sum;
        }

        /// <summary>Оценка позиции для лучевого поиска: собранное — главное, перспективность доски — вторичное.</summary>
        public long BeamEval()
        {
            // Главное — сколько целей ещё не закрыто (каждая ≥ 1 игла; птичка — по одной).
            // Дальше — насколько крупная группа уже собрана под каждую цель (доля остатка):
            // цель, которую можно закрыть одним уколом, почти «стоит» закрытой.
            long units = 0, ratioSum = 0;
            int maxRem = 0;
            foreach (var kv in _goalProgress)
            {
                if (kv.Value <= 0) continue;
                if (kv.Key == GameConfig.GOAL_BIRD) { units += kv.Value; continue; }
                units++;
                if (kv.Value > maxRem) maxRem = kv.Value;
                int maxG = MaxGroupOfColor(kv.Key);
                ratioSum += 10000L * System.Math.Min(maxG, kv.Value) / kv.Value;
            }
            // «Ком» любого цвета: его можно докрасить в цель следующими красками (так и собираются большие группы)
            if (maxRem > 0) ratioSum += BEAM_BLOB_WEIGHT * System.Math.Min(MaxGroupOfColor(-1), maxRem) / maxRem;
            return -units * BEAM_PROGRESS_WEIGHT + ratioSum + BoardScore();
        }

        private int MaxGroupOfColor(int color)
        {
            _stampId++;
            int best = 0;
            for (int c = 0; c < _cols; c++)
            for (int r = 0; r < _rows; r++)
            {
                if (_stamp[c, r] == _stampId) continue;
                var cell = _grid[c, r];
                if (cell == null || !cell.IsFloodFillable || _fog[c, r]) continue;
                if (color >= 0 && cell.colorIndex != color) continue;
                int cc = cell.colorIndex;
                int size = 0;
                _stamp[c, r] = _stampId;
                _stack.Push((c, r));
                while (_stack.Count > 0)
                {
                    var (x, y) = _stack.Pop();
                    size++;
                    TryStamp(x - 1, y, cc); TryStamp(x + 1, y, cc);
                    TryStamp(x, y - 1, cc); TryStamp(x, y + 1, cc);
                }
                if (size > best) best = size;
            }
            return best;
        }

        /// <summary>Отпечаток состояния — чтобы не держать в луче одинаковые позиции.</summary>
        public ulong Fingerprint()
        {
            ulong h = 1469598103934665603UL;
            void Mix(int v) { h ^= (uint)v; h *= 1099511628211UL; }
            for (int c = 0; c < _cols; c++)
            for (int r = 0; r < _rows; r++)
            {
                var s = _grid[c, r];
                Mix(((int)s.cellType << 16) ^ ((int)s.boostType << 8) ^ s.colorIndex ^ (_fog[c, r] ? 1 << 24 : 0));
            }
            foreach (int v in _refillHead) Mix(v);
            foreach (int v in _boostQueueHead) Mix(v);
            foreach (var kv in _goalProgress) { Mix(kv.Key); Mix(kv.Value); }
            return h;
        }

        private struct CellChange
        {
            public BallCell  cell;
            public int       color;
            public CellType  type;
            public BoostType boost;
            public bool      target;
            public bool      isFog;   // запись о снятом тумане: клетка (fc, fr)
            public int       fc, fr;
        }

        /// <summary>Снять туман с клетки (с записью для отката).</summary>
        private void RevealFog(int c, int r, List<CellChange> changes)
        {
            if (!InBounds(c, r) || !_fog[c, r]) return;
            _fog[c, r] = false;
            changes.Add(new CellChange { isFog = true, fc = c, fr = r });
        }

        /// <summary>
        /// Перекраска группы со срабатыванием бустов — копия логики GridManager.ApplyPaint/PaintBoostArea:
        /// бусты внутри группы (все — при GroupRepaint, только кликнутый — при DirectClick) перекрашивают
        /// свою зону в тот же цвет. Цепочек нет: буст, попавший в зону другого буста, просто становится шариком.
        /// Возвращает список изменений для отката.
        /// </summary>
        private List<CellChange> ApplyPaintMove(List<(int col, int row)> group, int newColor, int clickCol, int clickRow)
        {
            var changes = new List<CellChange>();

            var pending = new List<(int c, int r, BoostType type, int origColor)>();
            foreach (var (c, r) in group)
            {
                var cell = _grid[c, r];
                if (!cell.IsBoost) continue;
                bool activate = _config.boostActivationMode == BoostActivationMode.GroupRepaint
                             || (c == clickCol && r == clickRow);
                if (activate) pending.Add((c, r, cell.boostType, cell.colorIndex));
            }

            var painted = new HashSet<(int, int)>(group);
            foreach (var (c, r) in group)
                Recolor(_grid[c, r], newColor, changes);

            // Как GridManager.RevealFogAround: перекраска снимает туман с соседних клеток
            foreach (var (c, r) in group)
            {
                RevealFog(c - 1, r, changes); RevealFog(c + 1, r, changes);
                RevealFog(c, r - 1, changes); RevealFog(c, r + 1, changes);
            }

            foreach (var (bc, br, type, origColor) in pending)
            {
                foreach (var (c, r) in BoostArea(type, bc, br, origColor))
                {
                    if (!InBounds(c, r) || painted.Contains((c, r))) continue;
                    RevealFog(c, r, changes); // буст разгоняет туман во всей зоне
                    var cell = _grid[c, r];
                    if (cell == null || cell.IsEmpty || cell.IsBird) continue; // птичек бусты не трогают
                    // Бомба превращает блок-преграду в обычный шарик (как GridManager.PaintBoostArea)
                    if (cell.IsIndestructible && type != BoostType.Bomb) continue;
                    painted.Add((c, r));
                    Recolor(cell, newColor, changes);
                }
            }
            return changes;
        }

        private List<(int c, int r)> BoostArea(BoostType type, int bc, int br, int origColor)
        {
            var cells = new List<(int, int)>();
            switch (type)
            {
                case BoostType.Bomb:
                    for (int dc = -1; dc <= 1; dc++)
                    for (int dr = -1; dr <= 1; dr++)
                        if (dc != 0 || dr != 0) cells.Add((bc + dc, br + dr));
                    // Как в GridManager.PaintBoostArea: +1 клетка по каждой оси
                    cells.Add((bc, br + 2)); cells.Add((bc, br - 2));
                    cells.Add((bc - 2, br)); cells.Add((bc + 2, br));
                    break;
                case BoostType.PaintRow:
                    for (int c = 0; c < _cols; c++) cells.Add((c, br));
                    break;
                case BoostType.PaintColumn:
                    for (int r = 0; r < _rows; r++) cells.Add((bc, r));
                    break;
                case BoostType.PaintCross:
                    for (int c = 0; c < _cols; c++) cells.Add((c, br));
                    for (int r = 0; r < _rows; r++) if (r != br) cells.Add((bc, r));
                    break;
                case BoostType.PaintDiagonal:
                    for (int k = 1, maxK = System.Math.Max(_cols, _rows); k < maxK; k++)
                    {
                        cells.Add((bc + k, br + k)); cells.Add((bc - k, br - k));
                        cells.Add((bc + k, br - k)); cells.Add((bc - k, br + k));
                    }
                    break;
                case BoostType.PaintSameColor:
                    for (int c = 0; c < _cols; c++)
                    for (int r = 0; r < _rows; r++)
                    {
                        var cell = _grid[c, r];
                        if (cell == null || (!cell.IsBall && !cell.IsBoost)) continue;
                        if (cell.colorIndex == origColor) cells.Add((c, r));
                    }
                    break;
            }
            return cells;
        }

        private void Recolor(BallCell cell, int newColor, List<CellChange> changes)
        {
            changes.Add(new CellChange
            {
                cell = cell, color = cell.colorIndex, type = cell.cellType,
                boost = cell.boostType, target = cell.isTarget,
            });
            if (cell.IsBoost) { cell.cellType = CellType.Ball; cell.boostType = BoostType.None; }
            if (cell.IsIndestructible) cell.cellType = CellType.Ball;
            cell.colorIndex = newColor;
            cell.isTarget   = _targetColors.Contains(newColor);
        }

        private void Undo(List<CellChange> changes)
        {
            for (int i = changes.Count - 1; i >= 0; i--)
            {
                var ch = changes[i];
                if (ch.isFog) { _fog[ch.fc, ch.fr] = true; continue; }
                ch.cell.colorIndex = ch.color;
                ch.cell.cellType   = ch.type;
                ch.cell.boostType  = ch.boost;
                ch.cell.isTarget   = ch.target;
            }
        }

        /// <summary>
        /// Оценка доски: для каждой группы ещё нужного цвета — квадрат её «полезного» размера
        /// (сколько шариков засчитается, если её лопнуть; не больше остатка цели). Квадрат поощряет
        /// одну большую группу вместо россыпи мелких — то, что и нужно для иглы.
        /// </summary>
        private long BoardScore()
        {
            _stampId++;
            long score = 0;

            // Для птичек: строка птички в каждом столбце — группа, накрывающая клетки над птичкой,
            // ценна (одна игла по ней поднимет птичку на столько клеток)
            bool birds = BirdsRemaining > 0;
            if (birds)
                for (int c = 0; c < _cols; c++) _birdRowCache[c] = BirdRow(c);

            for (int c = 0; c < _cols; c++)
            for (int r = 0; r < _rows; r++)
            {
                if (_stamp[c, r] == _stampId) continue;
                var cell = _grid[c, r];
                if (cell == null || !cell.IsFloodFillable || _fog[c, r]) continue;

                int color = cell.colorIndex;
                int size  = 0;
                int above = 0; // клеток группы над птичками
                _stamp[c, r] = _stampId;
                _stack.Push((c, r));
                while (_stack.Count > 0)
                {
                    var (x, y) = _stack.Pop();
                    size++;
                    if (birds && y < _birdRowCache[x]) above++;
                    TryStamp(x - 1, y, color);
                    TryStamp(x + 1, y, color);
                    TryStamp(x, y - 1, color);
                    TryStamp(x, y + 1, color);
                }

                if (_goalProgress.TryGetValue(color, out int rem) && rem > 0)
                {
                    long useful = System.Math.Min(size, rem);
                    score += useful * useful;
                }
                if (above > 0)
                {
                    long lift = (long)above * BIRD_LIFT_WEIGHT;
                    score += lift * lift;
                }
            }
            return score;
        }

        private void TryStamp(int x, int y, int color)
        {
            if (!InBounds(x, y) || _stamp[x, y] == _stampId) return;
            var n = _grid[x, y];
            if (n == null || !n.IsFloodFillable || n.colorIndex != color || _fog[x, y]) return;
            _stamp[x, y] = _stampId;
            _stack.Push((x, y));
        }

        /// <summary>Лучший ход по оценке; в исследовательских партиях иногда — случайный из топ-N.</summary>
        private T PickMove<T>(List<(T move, long score)> candidates)
        {
            candidates.Sort((a, b) => b.score.CompareTo(a.score));
            if (_exploreP > 0 && candidates.Count > 1 && _rng.NextDouble() < _exploreP)
                return candidates[_rng.Next(System.Math.Min(EXPLORE_TOP, candidates.Count))].move;
            return candidates[0].move;
        }

        // ── ГРАВИТАЦИЯ + ПОПОЛНЕНИЕ (копия StandardPass/FlowThroughPass из GridManager,
        //    без view/анимаций — только финальное состояние данных). ──────────────────

        private void ApplyGravityAndRefill()
        {
            if (_fillMode == IndestructibleFillMode.FlowThrough) FlowThroughPass();
            else StandardPass();
        }

        private void StandardPass()
        {
            for (int c = 0; c < _cols; c++)
            {
                var sections = GetColumnSections(c);
                foreach (var (secStart, secEnd) in sections)
                {
                    CompactSection(c, secStart, secEnd);

                    var emptyRows = CollectEmptyRows(c, secStart, secEnd);
                    if (_fillMode == IndestructibleFillMode.LeaveGaps)
                        emptyRows = ExcludeRowsAdjacentToBlock(c, secStart, secEnd, emptyRows);

                    foreach (int emptyRow in emptyRows)
                        _grid[c, emptyRow] = MakeNewCell(c);
                }
            }
        }

        private void FlowThroughPass()
        {
            for (int c = 0; c < _cols; c++)
                CompactColumnIgnoringBlocks(c);

            for (int c = 0; c < _cols; c++)
            {
                if (_gravity == GravityDirection.Up)
                {
                    for (int r = _rows - 1; r >= 0; r--)
                    {
                        if (_grid[c, r].IsIndestructible) continue;
                        if (!_grid[c, r].IsEmpty) break;
                        _grid[c, r] = MakeNewCell(c);
                    }
                }
                else
                {
                    for (int r = 0; r < _rows; r++)
                    {
                        if (_grid[c, r].IsIndestructible) continue;
                        if (!_grid[c, r].IsEmpty) break;
                        _grid[c, r] = MakeNewCell(c);
                    }
                }
            }
        }

        /// <summary>Уплотнение внутри секции (между блоками) — копия CollectFallsInSection.</summary>
        private void CompactSection(int col, int rowA, int rowB)
        {
            if (_gravity == GravityDirection.Down)
            {
                var balls = new List<BallCell>();
                for (int r = rowB; r >= rowA; r--)
                {
                    var cell = _grid[col, r];
                    if (!cell.IsEmpty && !cell.IsIndestructible) balls.Add(cell);
                }
                int target = rowB;
                foreach (var cell in balls) _grid[col, target--] = cell;
                for (int r = rowA; r <= target; r++) _grid[col, r] = BallCell.Empty();
            }
            else
            {
                var balls = new List<BallCell>();
                for (int r = rowA; r <= rowB; r++)
                {
                    var cell = _grid[col, r];
                    if (!cell.IsEmpty && !cell.IsIndestructible) balls.Add(cell);
                }
                LetBirdsPassFreshBoosts(balls);
                int target = rowA;
                foreach (var cell in balls) _grid[col, target++] = cell;
                for (int r = target; r <= rowB; r++) _grid[col, r] = BallCell.Empty();
            }
        }

        /// <summary>Уплотнение колонки целиком, игнорируя блоки — копия CollectFlowThroughMoves.</summary>
        private void CompactColumnIgnoringBlocks(int col)
        {
            var original = new BallCell[_rows];
            for (int r = 0; r < _rows; r++) original[r] = _grid[col, r];

            var balls = new List<BallCell>();

            if (_gravity == GravityDirection.Down)
            {
                for (int r = _rows - 1; r >= 0; r--)
                    if (!original[r].IsEmpty && !original[r].IsIndestructible) balls.Add(original[r]);

                for (int r = 0; r < _rows; r++)
                    if (!original[r].IsIndestructible) _grid[col, r] = BallCell.Empty();

                int idx = 0;
                for (int r = _rows - 1; r >= 0 && idx < balls.Count; r--)
                {
                    if (original[r].IsIndestructible) continue;
                    _grid[col, r] = balls[idx++];
                }
            }
            else
            {
                for (int r = 0; r < _rows; r++)
                    if (!original[r].IsEmpty && !original[r].IsIndestructible) balls.Add(original[r]);
                LetBirdsPassFreshBoosts(balls);

                for (int r = 0; r < _rows; r++)
                    if (!original[r].IsIndestructible) _grid[col, r] = BallCell.Empty();

                int idx = 0;
                for (int r = 0; r < _rows && idx < balls.Count; r++)
                {
                    if (original[r].IsIndestructible) continue;
                    _grid[col, r] = balls[idx++];
                }
            }
        }

        private List<(int start, int end)> GetColumnSections(int col)
        {
            var sections = new List<(int, int)>();
            int secStart = 0;
            for (int r = 0; r < _rows; r++)
            {
                if (_grid[col, r].IsIndestructible)
                {
                    if (r > secStart) sections.Add((secStart, r - 1));
                    secStart = r + 1;
                }
            }
            if (secStart < _rows) sections.Add((secStart, _rows - 1));
            return sections;
        }

        /// <summary>Копия GridManager.ExcludeRowsAdjacentToBlock — локальная «дырка» у блока, не вся секция.</summary>
        private List<int> ExcludeRowsAdjacentToBlock(int col, int secStart, int secEnd, List<int> emptyRows)
        {
            bool aboveBlock = secStart > 0         && _grid[col, secStart - 1].IsIndestructible;
            bool belowBlock = secEnd   < _rows - 1 && _grid[col, secEnd   + 1].IsIndestructible;
            if (!aboveBlock && !belowBlock) return emptyRows;

            var result = new List<int>(emptyRows.Count);
            foreach (int r in emptyRows)
            {
                if (aboveBlock && r == secStart) continue;
                if (belowBlock && r == secEnd)   continue;
                result.Add(r);
            }
            return result;
        }

        private List<int> CollectEmptyRows(int col, int rowA, int rowB)
        {
            var result = new List<int>();
            if (_gravity == GravityDirection.Down)
            {
                for (int r = rowA; r <= rowB; r++)
                    if (!_grid[col, r].IsIndestructible && _grid[col, r].IsEmpty) result.Add(r);
            }
            else
            {
                for (int r = rowB; r >= rowA; r--)
                    if (!_grid[col, r].IsIndestructible && _grid[col, r].IsEmpty) result.Add(r);
            }
            return result;
        }

        private BallCell MakeNewCell(int col)
        {
            int code = DequeueRefill(col);
            if (code == -1) code = _config.GetRandomColorIndex();

            var cell = BallCell.FromCode(code);
            if (cell.IsBall && _targetColors.Contains(cell.colorIndex))
                cell.isTarget = true;
            return cell;
        }

        /// <summary>Своя независимая «голова» очереди — реальные ColumnRefillQueue не трогаем.</summary>
        private int DequeueRefill(int col)
        {
            if (col < 0 || col >= _cols) return -1;
            var arr  = _refillCells[col];
            int head = _refillHead[col];
            if (head >= arr.Length) { RefillExhausted = true; return -1; }
            _refillHead[col] = head + 1;
            return arr[head];
        }
    }
}
