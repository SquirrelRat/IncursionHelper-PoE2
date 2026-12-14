using System;
using System.Collections.Generic;
using System.Drawing;
using System.Numerics;
using ExileCore2;
using ExileCore2.PoEMemory;
using ExileCore2.PoEMemory.Components;
using ExileCore2.PoEMemory.MemoryObjects;
using RectangleF = ExileCore2.Shared.RectangleF;

namespace IncursionHelper
{
    public enum PedestalState { NotActivated, Queued, Activated }

    public class PedestalInfo
    {
        public Entity Entity;
        public int Number;
        public long ActivatedSeq;
        public long QueuePosition;
        public PedestalState State;
        public Vector2 ScreenPosition;
        public bool IsNext;
        // Cached disc label: activation seq when activated, pedestal
        // number otherwise. Rebuilt only when the value changes.
        public string DiscText = string.Empty;

        private StateMachine _stateMachine;
        private Render _render;
        private Vector3 _posOffset;
        private bool _posOffsetCached;
        private long _discTextValue = long.MinValue;

        // Polled from Tick at 10 Hz, not on every Render frame. The
        // StateMachine component is looked up once and cached.
        public void PollState()
        {
            ActivatedSeq = 0;
            QueuePosition = 0;
            if (Entity == null || !Entity.IsValid)
            {
                State = PedestalState.NotActivated;
                return;
            }

            _stateMachine ??= Entity.GetComponent<StateMachine>();
            if (_stateMachine?.States != null)
            {
                foreach (var state in _stateMachine.States)
                {
                    if (state.Name == "activated") ActivatedSeq = state.Value;
                    if (state.Name == "queued") QueuePosition = state.Value;
                }
            }

            State = ActivatedSeq > 0 ? PedestalState.Activated :
                    QueuePosition > 0 ? PedestalState.Queued :
                    PedestalState.NotActivated;

            var discValue = State == PedestalState.Activated ? ActivatedSeq : Number;
            if (discValue != _discTextValue)
            {
                _discTextValue = discValue;
                DiscText = discValue.ToString();
            }
        }

        public void UpdateScreen(Camera camera)
        {
            if (Entity == null || !Entity.IsValid || camera == null)
            {
                ScreenPosition = Vector2.Zero;
                return;
            }

            // Cache the Render component and the constant Pos offset
            // (Entity.Pos == Render.Pos + offset) instead of paying
            // Entity.Pos's internal component lookup every frame.
            _render ??= Entity.GetComponent<Render>();
            Vector3 pos;
            if (_render == null)
            {
                pos = Entity.Pos;
            }
            else
            {
                if (!_posOffsetCached)
                {
                    _posOffset = Entity.Pos - _render.Pos;
                    _posOffsetCached = true;
                }
                pos = _render.Pos + _posOffset;
            }
            ScreenPosition = camera.WorldToScreen(pos);
        }
    }


    public partial class IncursionHelper
    {
        private readonly List<PedestalInfo> _pedestals = new();
        private Entity _altarEntity;
        private StateMachine _altarStateMachine;
        private readonly Dictionary<string, long> _encounterStates = new();
        private string _encounterPhaseSuffix = string.Empty;
        private string _counterText = string.Empty;
        private Color _counterColor = Color.White;
        private PedestalInfo _nextPedestal;

        // Link plan rebuilt on the 10 Hz poll, drawn every frame.
        // From == null means the segment starts at the altar entity.
        private sealed class PedestalLink
        {
            public PedestalInfo From;
            public PedestalInfo To;
            public bool IsArrow;
            public bool IsGuide;
        }
        private readonly List<PedestalLink> _linkPool = new();
        private int _linkCount;
        private readonly List<PedestalInfo> _activatedScratch = new();
        private readonly List<Vector2> _arcPoints = new();
        private readonly List<float> _arcCumLen = new();
        private int _activatedCount;
        private int _totalCount;
        private bool _crystalComplete;
        private bool _encounterKnown;
        private bool _encounterOpen;
        private bool _isComplete;
        private DateTime _lastDetectionPoll = DateTime.MinValue;
        private DateTime _lastReconcileScan = DateTime.MinValue;
        private static readonly TimeSpan _detectionPollInterval = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan _reconcileInterval = TimeSpan.FromSeconds(1);
        // Verified live (Venom Crypts): this encounter template spawns
        // crystals _1.._6. Used only as a re-scan trigger, never as the
        // denominator shown to the player.
        private const int ExpectedPedestalCount = 6;

        private void ScanEntities()
        {
            var entities = GameController.EntityListWrapper?.Entities;
            if (entities == null) return;
            foreach (var entity in entities) EntityAdded(entity);
        }

        public override void Tick()
        {
            if (!Settings.Enable.Value || !GameController.InGame) return;

            var now = DateTime.UtcNow;
            if (now - _lastDetectionPoll < _detectionPollInterval) return;
            _lastDetectionPoll = now;

            // Reconcile only while detection is incomplete. EntityAdded
            // can miss entities spawned before load or during an area
            // swap; scanning the whole entity list every poll (10 Hz)
            // would waste main-thread time in unrelated areas.
            var incomplete = (_pedestals.Count > 0 && _altarEntity == null)
                || (_altarEntity != null && _pedestals.Count < ExpectedPedestalCount);
            if (incomplete && now - _lastReconcileScan >= _reconcileInterval)
            {
                _lastReconcileScan = now;
                ScanEntities();
            }

            // Pruning stale entries here self-heals the denominator when
            // EntityRemoved was missed during an area swap.
            _pedestals.RemoveAll(p => p.Entity == null || !p.Entity.IsValid);
            foreach (var p in _pedestals) p.PollState();

            PollEncounterStates();
            RefreshCounts();
            PollGroundMedallions();
        }

        private void PollEncounterStates()
        {
            _encounterStates.Clear();
            if (_altarEntity == null || !_altarEntity.IsValid) return;

            _altarStateMachine ??= _altarEntity.GetComponent<StateMachine>();
            if (_altarStateMachine?.States == null) return;

            foreach (var state in _altarStateMachine.States)
            {
                if (!string.IsNullOrEmpty(state.Name)) _encounterStates[state.Name] = state.Value;
            }
        }

        private void RefreshCounts()
        {
            _activatedCount = 0;
            var maxNumber = 0;
            foreach (var p in _pedestals)
            {
                if (p.State == PedestalState.Activated) _activatedCount++;
                if (p.Number > maxNumber) maxNumber = p.Number;
            }

            // Numbers are 1-based and contiguous in the verified template
            // (live: Crystal_1..Crystal_6), so a missing middle crystal
            // still shows x/6 instead of shrinking the denominator to x/5
            // while the scan has not found it yet.
            _totalCount = Math.Max(_pedestals.Count, maxNumber);
            _crystalComplete = _totalCount > 0
                && _pedestals.Count >= _totalCount
                && _activatedCount == _totalCount;

            _encounterKnown = _encounterStates.ContainsKey("open");
            _encounterOpen = _encounterKnown && _encounterStates["open"] > 0;

            // When the encounter exposes its own "open" state, that is
            // the authoritative unlock signal. Without it (older/other
            // templates), fall back to the previous crystal-only rule.
            _isComplete = _encounterKnown ? _encounterOpen : _crystalComplete;

            _encounterPhaseSuffix = BuildEncounterPhaseSuffix();
            BuildLinkPlan();
            RefreshCounterText();
        }

        private PedestalLink GetLink(int index)
        {
            while (_linkPool.Count <= index) _linkPool.Add(new PedestalLink());
            return _linkPool[index];
        }

        private void BuildLinkPlan()
        {
            _linkCount = 0;
            _activatedScratch.Clear();
            foreach (var p in _pedestals)
            {
                p.IsNext = false;
                if (p.State == PedestalState.Activated) _activatedScratch.Add(p);
            }
            _activatedScratch.Sort(static (a, b) => a.ActivatedSeq.CompareTo(b.ActivatedSeq));

            for (var i = 1; i < _activatedScratch.Count; i++)
            {
                var link = GetLink(_linkCount++);
                link.From = _activatedScratch[i - 1];
                link.To = _activatedScratch[i];
                link.IsArrow = false;
                link.IsGuide = false;
            }

            // NEXT: the queued pedestal whose queued value points at the
            // last activated seq (verified live semantics).
            _nextPedestal = null;
            if (_activatedScratch.Count > 0)
            {
                var lastSeq = _activatedScratch[_activatedScratch.Count - 1].ActivatedSeq;
                foreach (var p in _pedestals)
                {
                    if (p.State == PedestalState.Queued && p.QueuePosition == lastSeq) { _nextPedestal = p; break; }
                }
            }
            if (_nextPedestal != null)
            {
                _nextPedestal.IsNext = true;
                var link = GetLink(_linkCount++);
                link.From = _activatedScratch.Count > 0 ? _activatedScratch[_activatedScratch.Count - 1] : null;
                link.To = _nextPedestal;
                link.IsArrow = true;
                link.IsGuide = false;
            }

            // Faded guide arcs continuing past NEXT through the pedestals
            // that are not done yet. Pedestal numbers run in ring order
            // around the altar (verified live: _1.._6 ascend angularly),
            // so the guide is the open number chain NEXT -> NEXT+1 -> ...
            // It stops at the last pedestal (no wrap back to _1) and
            // before connecting into any activated pedestal.
            if (_nextPedestal != null)
            {
                var prev = _nextPedestal;
                for (var n = _nextPedestal.Number + 1; ; n++)
                {
                    PedestalInfo cur = null;
                    foreach (var p in _pedestals)
                    {
                        if (p.Number == n) { cur = p; break; }
                    }
                    if (cur == null || cur.State == PedestalState.Activated) break;

                    var link = GetLink(_linkCount++);
                    link.From = prev;
                    link.To = cur;
                    link.IsArrow = false;
                    link.IsGuide = true;
                    prev = cur;
                }
            }

        }

        private void RefreshCounterText()
        {
            if (_encounterOpen)
            {
                _counterText = "OPEN";
                _counterColor = Color.LimeGreen;
                return;
            }
            if (!_encounterKnown && _crystalComplete)
            {
                // No encounter "open" state readable: keep the previous
                // crystal-only COMPLETE behaviour.
                _counterText = "COMPLETE";
                _counterColor = Color.LimeGreen;
                return;
            }

            _counterColor = Color.White;
            var text = $"Incursion: {_activatedCount}/{_totalCount}";
            if (_crystalComplete && _encounterKnown)
            {
                text += " COMPLETE awaiting open";
                _counterColor = Color.Gold;
            }
            if (!string.IsNullOrEmpty(_encounterPhaseSuffix)) text += " | " + _encounterPhaseSuffix;
            _counterText = text;
        }

        private string BuildEncounterPhaseSuffix()
        {
            if (!Settings.ShowEncounterPhase.Value || !_encounterKnown || _encounterOpen) return string.Empty;

            // Only values whose meaning is unambiguous are summarised.
            // Raw encounter "activated"/"elevator" are deliberately NOT
            // presented as progress during the crystal phase: in the
            // verified live sample encounter activated=3 while only 1
            // crystal was activated, and elevator=2 before crystals were
            // done, so neither maps to crystal progress without a live
            // transition test (which the user cannot run per-area).
            var hasBosses = _encounterStates.TryGetValue("alive_bosses", out var bosses) && bosses > 0;
            var hasMons = _encounterStates.TryGetValue("alive_mons", out var mons) && mons > 0;
            long elevator = 0;
            long progress = 0;
            var hasElevator = _crystalComplete && _encounterStates.TryGetValue("elevator", out elevator) && elevator > 0;
            var hasProgress = _crystalComplete && _encounterStates.TryGetValue("progress", out progress) && progress > 0;
            if (!hasBosses && !hasMons && !hasElevator && !hasProgress) return string.Empty;

            var parts = new List<string>(4);
            if (hasBosses) parts.Add($"bosses {bosses}");
            if (hasMons) parts.Add($"alive {mons}");
            if (hasElevator) parts.Add($"elevator {elevator}");
            if (hasProgress) parts.Add($"progress {progress}");
            return string.Join(" | ", parts);
        }
        private static Color WithAlpha(Color c, int alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

        private static Color Blend(Color a, Color b, float t, int alpha)
        {
            t = Math.Clamp(t, 0f, 1f);
            return Color.FromArgb(alpha,
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        // Animation clock in seconds; every animated element derives its
        // phase from this one clock so they stay in sync. A negative
        // time means animation is off: dash patterns freeze at their
        // static layout and marching overlays are not drawn.
        // Epoch-relative: seconds since plugin load. (Ticks since year 1
        // cast to float loses all precision at that magnitude and froze
        // every dash phase when animation was first added.)
        private static readonly DateTime _animEpoch = DateTime.UtcNow;

        private static float AnimNow() => (float)(DateTime.UtcNow - _animEpoch).TotalSeconds;

        private void RenderCounterPill(Camera camera, Vector2? altarPos)
        {
            if (_totalCount == 0 && !_encounterOpen) return;
            if (string.IsNullOrEmpty(_counterText)) return;

            if (camera == null) return;

            // Sit the pill just above the encounter's on-screen bounds
            // so it never lands on enemy nameplates at the altar (the
            // old altar-centred label did exactly that).
            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var minY = float.MaxValue;
            foreach (var p in _pedestals)
            {
                var s = p.ScreenPosition;
                if (s == Vector2.Zero) continue;
                if (s.X < minX) minX = s.X;
                if (s.X > maxX) maxX = s.X;
                if (s.Y < minY) minY = s.Y;
            }
            if (altarPos.HasValue)
            {
                var a = altarPos.Value;
                if (a.X < minX) minX = a.X;
                if (a.X > maxX) maxX = a.X;
                if (a.Y < minY) minY = a.Y;
            }
            if (minX == float.MaxValue) return;

            var textSize = Graphics.MeasureText(_counterText);
            var radius = Settings.CircleRadius.Value;
            const float pipRadius = 5f;
            const float pipGap = 13f;
            var pipCount = _totalCount;
            var pillW = textSize.X + 24 + (pipCount > 0 ? pipCount * pipGap + 6 : 0) + 8;
            var pillH = Math.Max(textSize.Y, pipRadius * 2) + 12;
            var pillX = (minX + maxX) / 2f - pillW / 2f;
            var pillY = minY - radius - pillH - 12;

            var screenW = (float)camera.Width;
            var screenH = (float)camera.Height;
            if (screenW > 0) pillX = Math.Clamp(pillX, 6, Math.Max(6, screenW - pillW - 6));
            if (pillY < 36) pillY = 36;
            if (screenH > 0 && pillY + pillH > screenH - 6) pillY = Math.Max(36, screenH - pillH - 6);

            Graphics.DrawBox(new RectangleF(pillX, pillY, pillW, pillH), Color.FromArgb(200, 0, 0, 0), 5f);
            var textX = pillX + 12;
            var textY = pillY + (pillH - textSize.Y) / 2f;
            Graphics.DrawText(_counterText, new Vector2(textX, textY), _counterColor);

            var pipX = textX + textSize.X + 10;
            var pipY = pillY + pillH / 2f;
            var activatedCol = WithAlpha(Settings.ActivatedColor.Value, 255);
            var nextCol = WithAlpha(Settings.QueuedColor.Value, 255);
            var todoCol = Blend(Settings.NotActivatedColor.Value, Color.DimGray, 0.55f, 170);
            for (var i = 0; i < pipCount; i++)
            {
                var c = new Vector2(pipX + i * pipGap + pipRadius, pipY);
                if (i < _activatedCount) Graphics.DrawCircleFilled(c, pipRadius, activatedCol, 12);
                else if (i == _activatedCount && _nextPedestal != null) Graphics.DrawCircle(c, pipRadius, nextCol, 2f);
                else Graphics.DrawCircleFilled(c, pipRadius, todoCol, 12);
            }
        }

        private void RenderPedestalDiscs()
        {
            var showDiscs = Settings.ShowCircles.Value;
            var showNumbers = Settings.ShowNumbers.Value;
            var radius = Settings.CircleRadius.Value;
            var thickness = Settings.CircleThickness.Value;

            // Fills are near-opaque so each state reads at a glance.
            var activatedRing = WithAlpha(Settings.ActivatedColor.Value, 255);
            var activatedFill = Blend(Settings.ActivatedColor.Value, Color.Black, 0.5f, 255);
            var queuedRing = WithAlpha(Settings.QueuedColor.Value, 255);
            var queuedFill = Blend(Settings.QueuedColor.Value, Color.Black, 0.62f, 255);
            var todoRing = WithAlpha(Settings.NotActivatedColor.Value, 210);
            var todoFill = Blend(Settings.NotActivatedColor.Value, Color.Black, 0.85f, 255);

            using (Graphics.SetTextScale(Settings.NumberScale.Value))
            {
                foreach (var p in _pedestals)
                {
                    if (p.ScreenPosition == Vector2.Zero) continue;
                    var center = p.ScreenPosition;

                    if (showDiscs)
                    {
                        var (fill, ring) = p.State switch
                        {
                            PedestalState.Activated => (activatedFill, activatedRing),
                            PedestalState.Queued => (queuedFill, queuedRing),
                            _ => (todoFill, todoRing)
                        };
                        // Rounded box with rounding == radius renders as a
                        // disc (and is cheaper than a segmented fan).
                        Graphics.DrawBox(new RectangleF(center.X - radius, center.Y - radius, radius * 2, radius * 2), fill, radius);
                        // Segmented ring from a cached unit ring instead of
                        // Graphics.DrawCircle, which in this build also
                        // stamps an inscribed triangle inside the circle.
                        DrawUnitRing(center, radius, thickness, ring, dashed: false);
                        if (p.IsNext) DrawUnitRing(center, radius + 6f, 2f, ring, dashed: true);
                    }

                    if (!showNumbers) continue;

                    var size = Graphics.MeasureText(p.DiscText);
                    var pos = new Vector2(center.X - size.X / 2, center.Y - size.Y / 2);
                    var textColor = p.State == PedestalState.Activated ? Color.White : Settings.NumberColor.Value;
                    Graphics.DrawText(p.DiscText, pos, textColor);

                    if (p.IsNext)
                    {
                        var nextSize = Graphics.MeasureText("NEXT");
                        var pillW = nextSize.X + 12;
                        var pillH = nextSize.Y + 6;
                        var pillX = center.X - pillW / 2;
                        var pillY = center.Y - radius - pillH - 12;
                        Graphics.DrawBox(new RectangleF(pillX, pillY, pillW, pillH), Color.FromArgb(205, 0, 0, 0), 4f);
                        Graphics.DrawText("NEXT", new Vector2(pillX + 6, pillY + 3), Settings.NextUpColor.Value);
                    }
                }
            }
        }

        private static readonly Vector2[] _unitRing = BuildUnitRing(24);

        private static Vector2[] BuildUnitRing(int segments)
        {
            var pts = new Vector2[segments];
            for (var i = 0; i < segments; i++)
            {
                var a = Math.PI * 2 * i / segments;
                pts[i] = new Vector2((float)Math.Cos(a), (float)Math.Sin(a));
            }
            return pts;
        }

        // Unit ring from the cached points; dashed draws 2 of every
        // 3 segments (same dash pattern as the guide arcs).
        private void DrawUnitRing(Vector2 center, float radius, float thickness, Color color, bool dashed)
        {
            for (var i = 0; i < _unitRing.Length; i++)
            {
                if (dashed && i % 3 == 0) continue;
                var a = center + _unitRing[i] * radius;
                var b = center + _unitRing[(i + 1) % _unitRing.Length] * radius;
                Graphics.DrawLine(a, b, thickness, color);
            }
        }

        // Line with a dark halo underlay so faded colors stay readable
        // on busy ground.
        private void DrawHaloLine(Vector2 a, Vector2 b, float thickness, Color color)
        {
            Graphics.DrawLine(a, b, thickness + 2f, Color.FromArgb(120, 0, 0, 0));
            Graphics.DrawLine(a, b, thickness, color);
        }

        private void DrawArrowHead(Vector2 tip, Vector2 dir, float radius, Color color)
        {
            var perp = new Vector2(-dir.Y, dir.X);
            var headLen = radius * 0.9f;
            var headHalf = radius * 0.55f;
            var backL = tip - dir * headLen + perp * headHalf;
            var backR = tip - dir * headLen - perp * headHalf;
            Graphics.DrawTriangleFilledMultiColor(backL, backR, tip, color, color, color);
        }

        private void RenderLinks(Vector2? altarPos)
        {
            // Links follow the pedestal ring: arcs around the altar screen
            // position through both endpoints, radius interpolated along
            // the sweep so the isometric ellipse is followed. Activated
            // chain in seq order, then a gradient arrow into NEXT. Guide
            // arcs through the not-done pedestals (spatial ring order,
            // not a claimed activation sequence) are faded red dashes.
            // When animation is on, bright dashes march smoothly along
            // the arrow line toward NEXT, stopping before the arrowhead.
            // All other links stay static.
            // No bowed beziers whose control offset scaled with chord
            // length (that produced the arena-sized loop and the line
            // spearing across the screen). Falls back to a straight
            // segment when the altar position is unknown or an arc would
            // be degenerate.
            var radius = Settings.CircleRadius.Value;
            var thickness = Math.Max(2f, Settings.CircleThickness.Value);
            var activatedCol = WithAlpha(Settings.ActivatedColor.Value, 255);
            var queuedCol = WithAlpha(Settings.QueuedColor.Value, 255);
            var guideCol = WithAlpha(Settings.NotActivatedColor.Value, 165);
            var animT = Settings.AnimatePedestals.Value ? AnimNow() : -1f;

            for (var i = 0; i < _linkCount; i++)
            {
                var link = _linkPool[i];
                var to = link.To;
                if (to == null || to.ScreenPosition == Vector2.Zero) continue;

                Vector2 fromPos;
                if (link.From != null)
                {
                    if (link.From.ScreenPosition == Vector2.Zero) continue;
                    fromPos = link.From.ScreenPosition;
                }
                else if (altarPos.HasValue) fromPos = altarPos.Value;
                else continue;

                if (link.From != null && altarPos.HasValue
                    && DrawArcLink(fromPos, to.ScreenPosition, altarPos.Value, radius, thickness, link.IsArrow, activatedCol, queuedCol, link.IsGuide, guideCol, animT))
                    continue;

                DrawStraightLink(fromPos, to.ScreenPosition, radius, thickness, link.IsArrow, activatedCol, queuedCol, link.IsGuide, guideCol);
            }
        }

        private bool DrawArcLink(Vector2 from, Vector2 to, Vector2 center, float discRadius, float thickness, bool isArrow, Color activatedCol, Color queuedCol, bool isGuide, Color guideCol, float animT)
        {
            var v1 = from - center;
            var v2 = to - center;
            var r1 = v1.Length();
            var r2 = v2.Length();
            if (r1 < discRadius || r2 < discRadius) return false;

            var a1 = Math.Atan2(v1.Y, v1.X);
            var a2 = Math.Atan2(v2.Y, v2.X);
            var delta = a2 - a1;
            while (delta > Math.PI) delta -= Math.PI * 2;
            while (delta < -Math.PI) delta += Math.PI * 2;
            if (Math.Abs(delta) < 0.05) return false;

            var avgR = (r1 + r2) / 2;
            var trim = Math.Min(discRadius / avgR, Math.Abs(delta) * 0.45);
            var startA = a1 + Math.Sign(delta) * trim;
            // End angle must stay on the unwrapped branch (a1 + delta),
            // not raw a2: when the minor arc crosses the +/-180 degree
            // cut, a2 differs from a1 + delta by 2*pi and the sweep
            // would go the long way around instead of the short way.
            var endA = a1 + delta - Math.Sign(delta) * trim;
            var sweep = endA - startA;
            if (Math.Abs(sweep) < 0.02) return false;

            var rStart = r1 + (r2 - r1) * ((startA - a1) / delta);
            var rEnd = r1 + (r2 - r1) * ((endA - a1) / delta);
            var segments = (int)Math.Clamp(Math.Abs(sweep) * avgR / 10.0, 6, isArrow ? 40 : 24);
            var marchCol = Blend(queuedCol, Color.White, 0.55f, 210);

            if (isArrow)
            {
                _arcPoints.Clear();
                _arcCumLen.Clear();
            }

            var prev = Vector2.Zero;
            var lastPrev = Vector2.Zero;
            for (var s = 0; s <= segments; s++)
            {
                var t = (double)s / segments;
                var ang = startA + sweep * t;
                var rad = rStart + (rEnd - rStart) * t;
                var pt = new Vector2(center.X + (float)(rad * Math.Cos(ang)), center.Y + (float)(rad * Math.Sin(ang)));
                if (isArrow)
                {
                    _arcPoints.Add(pt);
                    _arcCumLen.Add(s == 0 ? 0f : _arcCumLen[s - 1] + Vector2.Distance(prev, pt));
                }
                if (s > 0)
                {
                    lastPrev = prev;
                    if (isGuide)
                    {
                        // Dashed: draw two segments, skip one. A dark halo
                        // underlay keeps the faded red readable on busy
                        // ground (blood-flecked stone camouflaged it).
                        if (s % 3 != 0)
                            DrawHaloLine(prev, pt, thickness, guideCol);
                    }
                    else
                    {
                        var col = isArrow ? Blend(activatedCol, queuedCol, (float)t, 255) : activatedCol;
                        Graphics.DrawLine(prev, pt, isArrow ? thickness + 1f : thickness, col);
                    }
                }
                prev = pt;
            }

            if (isArrow && !isGuide && animT >= 0 && _arcPoints.Count > 1)
            {
                // Marching dashes interpolated along the arc polyline so
                // they glide smoothly (no per-segment stepping), clipped
                // to stop before the arrowhead so they stay on the line.
                var totalLen = _arcCumLen[_arcCumLen.Count - 1];
                var maxEnd = totalLen - discRadius * 0.9f - 6f;
                if (maxEnd > 18f)
                {
                    const float dashLen = 18f;
                    const float cycle = 36f;
                    var phase = (animT * 55f) % cycle;
                    for (var d = phase - cycle; d < maxEnd; d += cycle)
                    {
                        var startD = Math.Max(d, 0f);
                        var endD = Math.Min(d + dashLen, maxEnd);
                        if (endD <= startD) continue;
                        Graphics.DrawLine(PointAtArcDistance(startD), PointAtArcDistance(endD), thickness + 2.5f, marchCol);
                    }
                }
            }

            if (isArrow && !isGuide)
            {
                var dir = prev - lastPrev;
                var len = dir.Length();
                if (len < 0.001f) return true;
                dir /= len;
                DrawArrowHead(prev + dir * 2f, dir, discRadius, queuedCol);
            }
            return true;
        }

        private Vector2 PointAtArcDistance(float dist)
        {
            if (dist <= 0) return _arcPoints[0];
            for (var i = 1; i < _arcCumLen.Count; i++)
            {
                if (dist > _arcCumLen[i]) continue;
                var segLen = _arcCumLen[i] - _arcCumLen[i - 1];
                var f = segLen <= 0 ? 0f : (dist - _arcCumLen[i - 1]) / segLen;
                return _arcPoints[i - 1] + (_arcPoints[i] - _arcPoints[i - 1]) * f;
            }
            return _arcPoints[_arcPoints.Count - 1];
        }

        private void DrawStraightLink(Vector2 fromPos, Vector2 toPos, float radius, float thickness, bool isArrow, Color activatedCol, Color queuedCol, bool isGuide, Color guideCol)
        {
            var dir = toPos - fromPos;
            var len = dir.Length();
            if (len <= radius * 2 + 4) return;
            dir /= len;

            var start = fromPos + dir * radius;
            var tip = toPos - dir * (radius + 2f);

            if (isGuide)
            {
                DrawHaloLine(start, tip, thickness, guideCol);
                return;
            }

            if (!isArrow)
            {
                Graphics.DrawLine(start, tip, thickness, activatedCol);
                return;
            }

            Graphics.DrawLine(start, tip, thickness + 1f, activatedCol, queuedCol);
            DrawArrowHead(tip, dir, radius, queuedCol);
        }

    }
}
