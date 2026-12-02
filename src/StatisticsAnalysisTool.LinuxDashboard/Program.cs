using System.Net.Mime;
using System.Text.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.Network.Tracking;

var builder = WebApplication.CreateBuilder(args);

var snapshotPath = GetOption(args, "--snapshot")
                   ?? Path.Combine("artifacts", "linux-probe", "latest-snapshot.json");

var app = builder.Build();

app.MapGet("/", () => Results.Content(DashboardPage.Html, MediaTypeNames.Text.Html));
app.MapGet("/api/snapshot", async (CancellationToken cancellationToken) =>
{
    var payload = await SnapshotFileReader.ReadSerializedBytesAsync(snapshotPath, cancellationToken);
    return payload is null
        ? Results.NotFound(new { error = "Snapshot file not found.", path = Path.GetFullPath(snapshotPath) })
        : Results.Bytes(payload, MediaTypeNames.Application.Json);
});

app.MapGet("/api/health", () => SnapshotFileReader.GetStatus(snapshotPath));

app.Run();

static string? GetOption(string[] args, string name)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
        {
            return args[i + 1];
        }
    }

    return null;
}

internal static class SnapshotFileReader
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly Lock CacheSync = new();
    private static string? _cachedPath;
    private static DateTime _cachedWriteTimeUtc;
    private static long _cachedLength;
    private static byte[]? _cachedBytes;

    public static async Task<byte[]?> ReadSerializedBytesAsync(string path, CancellationToken cancellationToken)
    {
        var fullPath = ResolvePath(path);
        var info = new FileInfo(fullPath);
        if (!info.Exists)
        {
            return null;
        }

        lock (CacheSync)
        {
            if (_cachedBytes is not null
                && string.Equals(_cachedPath, fullPath, StringComparison.Ordinal)
                && _cachedWriteTimeUtc == info.LastWriteTimeUtc
                && _cachedLength == info.Length)
            {
                return _cachedBytes;
            }
        }

        var snapshot = await ReadAsync(fullPath, cancellationToken).ConfigureAwait(false);
        if (snapshot is null)
        {
            return null;
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonOptions);
        lock (CacheSync)
        {
            _cachedPath = fullPath;
            _cachedWriteTimeUtc = info.LastWriteTimeUtc;
            _cachedLength = info.Length;
            _cachedBytes = bytes;
        }

        return bytes;
    }

    public static async Task<TrackingPacketSnapshot?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
        {
            return null;
        }

        await using var stream = File.OpenRead(fullPath);
        var snapshot = await JsonSerializer.DeserializeAsync<TrackingPacketSnapshot>(stream, JsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return snapshot is null || snapshot.Session is not null
            ? snapshot
            : snapshot with { Session = TrackingSessionSummary.FromObservations(snapshot.Observations ?? []) };
    }

    public static string ResolvePath(string path)
    {
        if (Path.IsPathRooted(path))
        {
            return Path.GetFullPath(path);
        }

        var currentDirectoryPath = Path.GetFullPath(path);
        if (File.Exists(currentDirectoryPath))
        {
            return currentDirectoryPath;
        }

        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            var candidate = Path.GetFullPath(Path.Combine(directory.FullName, path));
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        return currentDirectoryPath;
    }

    public static object GetStatus(string path)
    {
        var fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
        {
            return new
            {
                snapshotPath = fullPath,
                exists = false,
                lastWriteTimeUtc = (DateTimeOffset?) null,
                ageSeconds = (double?) null
            };
        }

        var lastWriteTime = File.GetLastWriteTimeUtc(fullPath);
        var age = DateTimeOffset.UtcNow - new DateTimeOffset(lastWriteTime, TimeSpan.Zero);
        return new
        {
            snapshotPath = fullPath,
            exists = true,
            lastWriteTimeUtc = lastWriteTime,
            ageSeconds = Math.Max(0d, age.TotalSeconds)
        };
    }
}

internal static class DashboardPage
{
public const string Html = """
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>Albion Linux Tracker</title>
  <style>
    :root {
      color-scheme: light;
      --bg: #f6f7f2;
      --panel: #ffffff;
      --line: #d8ddcf;
      --text: #1c241f;
      --muted: #667064;
      --good: #197a4c;
      --accent: #255c7a;
      --warn: #a15c12;
      --bad: #b3261e;
    }
    * { box-sizing: border-box; }
    body {
      margin: 0;
      font-family: Inter, ui-sans-serif, system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif;
      background: var(--bg);
      color: var(--text);
    }
    header {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 16px;
      padding: 16px 24px;
      border-bottom: 1px solid var(--line);
      background: #eef1e8;
    }
    h1 {
      margin: 0;
      font-size: 20px;
      font-weight: 700;
    }
    main {
      padding: 20px 24px 32px;
      display: grid;
      gap: 16px;
    }
    .status {
      color: var(--muted);
      font-size: 13px;
      text-align: right;
    }
    .status strong {
      color: var(--text);
      font-weight: 700;
    }
    .status .live { color: var(--good); }
    .status .stale { color: var(--warn); }
    .grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
      gap: 12px;
    }
    .panel {
      background: var(--panel);
      border: 1px solid var(--line);
      border-radius: 8px;
      padding: 14px;
      min-width: 0;
    }
    .metric {
      display: flex;
      flex-direction: column;
      gap: 4px;
    }
    .metric span {
      color: var(--muted);
      font-size: 12px;
      text-transform: uppercase;
      letter-spacing: 0;
    }
    .metric strong {
      font-size: 26px;
      line-height: 1.1;
    }
    .metric.error strong { color: var(--bad); }
    .feature-panel {
      display: grid;
      gap: 12px;
    }
    .feature-title {
      display: flex;
      align-items: baseline;
      justify-content: space-between;
      gap: 12px;
      margin-bottom: 10px;
    }
    .feature-title h2 { margin: 0; }
    .feature-title span {
      color: var(--muted);
      font-size: 12px;
    }
    .stat-strip {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(150px, 1fr));
      gap: 8px;
    }
    .stat-chip {
      border: 1px solid var(--line);
      border-radius: 6px;
      padding: 9px 10px;
      background: #fbfcf8;
      min-width: 0;
    }
    .stat-chip span {
      display: block;
      color: var(--muted);
      font-size: 11px;
      text-transform: uppercase;
    }
    .stat-chip strong {
      display: block;
      margin-top: 4px;
      font-size: 20px;
      line-height: 1.1;
    }
    .breakdown {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(180px, 1fr));
      gap: 8px;
    }
    .breakdown-row {
      display: grid;
      grid-template-columns: 16px minmax(0, 1fr) auto;
      gap: 8px;
      align-items: center;
      min-width: 0;
    }
    .swatch {
      width: 10px;
      height: 10px;
      border-radius: 2px;
    }
    h2 {
      margin: 0 0 12px;
      font-size: 15px;
    }
    table {
      width: 100%;
      border-collapse: collapse;
      font-size: 13px;
    }
    th, td {
      padding: 7px 6px;
      border-bottom: 1px solid var(--line);
      text-align: left;
      vertical-align: top;
    }
    th {
      color: var(--muted);
      font-weight: 600;
    }
    td.num {
      text-align: right;
      font-variant-numeric: tabular-nums;
    }
    .signals {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(130px, 1fr));
      gap: 8px;
    }
    .signal {
      display: flex;
      align-items: center;
      gap: 8px;
      padding: 7px 9px;
      border: 1px solid var(--line);
      border-radius: 6px;
      color: var(--muted);
      min-width: 0;
    }
    .signal.on {
      color: var(--text);
      border-color: #9fc9ad;
      background: #edf7ef;
    }
    .dot {
      width: 8px;
      height: 8px;
      border-radius: 50%;
      background: #b6beb2;
      flex: 0 0 auto;
    }
    .on .dot { background: var(--good); }
    .wide {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(260px, 1fr));
      gap: 12px;
    }
    .empty {
      color: var(--warn);
      font-size: 14px;
    }
    @media (max-width: 820px) {
      header { align-items: flex-start; flex-direction: column; }
      .status { text-align: left; }
      .wide { grid-template-columns: 1fr; }
    }
  </style>
</head>
<body>
  <header>
    <h1>Albion Linux Tracker</h1>
    <div id="status" class="status">Loading snapshot...</div>
  </header>
  <main>
    <section class="grid" id="metrics"></section>
    <section class="grid" id="capture"></section>
    <section class="panel">
      <h2>Session Summary</h2>
      <div class="grid" id="session"></div>
    </section>
    <section class="panel feature-panel">
      <div class="feature-title">
        <h2>Gathering</h2>
        <span>Modeled after the Windows gathering totals panel</span>
      </div>
      <div id="gathering"></div>
    </section>
    <section class="panel">
      <h2>Feature Signals</h2>
      <div class="signals" id="signals"></div>
    </section>
    <section class="wide">
      <div class="panel">
        <h2>Top Events</h2>
        <table id="events"></table>
      </div>
      <div class="panel">
        <h2>Top Requests</h2>
        <table id="requests"></table>
      </div>
      <div class="panel">
        <h2>Top Responses</h2>
        <table id="responses"></table>
      </div>
    </section>
    <section class="panel">
      <h2>Observations</h2>
      <table id="observations"></table>
    </section>
  </main>
  <script>
    const fmt = new Intl.NumberFormat();

    async function loadSnapshot() {
      const status = document.getElementById('status');
      try {
        const [healthResponse, response] = await Promise.all([
          fetch('/api/health', { cache: 'no-store' }),
          fetch('/api/snapshot', { cache: 'no-store' })
        ]);
        const health = healthResponse.ok ? await healthResponse.json() : null;
        if (!response.ok) {
          const body = await response.json().catch(() => ({}));
          status.innerHTML = body.error ? `${escapeHtml(body.error)} ${escapeHtml(body.path || '')}` : 'Snapshot unavailable';
          clearView();
          return;
        }
        const snapshot = await response.json();
        render(snapshot);
        renderStatus(status, snapshot, health);
      } catch (error) {
        status.textContent = `Read failed: ${error.message}`;
        clearView();
      }
    }

    function clearView() {
      document.getElementById('metrics').innerHTML = '<div class="empty">No snapshot loaded.</div>';
      document.getElementById('capture').innerHTML = '';
      document.getElementById('session').innerHTML = '';
      document.getElementById('gathering').innerHTML = '';
      document.getElementById('signals').innerHTML = '';
      document.getElementById('events').innerHTML = '';
      document.getElementById('requests').innerHTML = '';
      document.getElementById('responses').innerHTML = '';
      document.getElementById('observations').innerHTML = '';
    }

    function render(snapshot) {
      renderMetrics(snapshot);
      renderCapture(snapshot.Capture);
      renderSession(snapshot.Session);
      renderGathering(snapshot.Session);
      renderSignals(snapshot.FeatureSignals || []);
      renderPacketTable('events', snapshot.Events || []);
      renderPacketTable('requests', snapshot.Requests || []);
      renderPacketTable('responses', snapshot.Responses || []);
      renderObservations(snapshot.Observations || []);
    }

    function renderStatus(status, snapshot, health) {
      const created = new Date(snapshot.CreatedAt);
      const ageSeconds = Number(health?.ageSeconds ?? 0);
      const state = ageSeconds <= 15 ? 'Live' : 'Stale';
      const stateClass = ageSeconds <= 15 ? 'live' : 'stale';
      status.innerHTML = `
        <strong class="${stateClass}">${state}</strong>
        <span>${fmt.format(Math.round(ageSeconds))}s old</span>
        <span>Snapshot: ${escapeHtml(created.toLocaleString())}</span>
      `;
    }

    function renderMetrics(snapshot) {
      const items = [
        ['Requests', snapshot.RequestCount],
        ['Responses', snapshot.ResponseCount],
        ['Events', snapshot.EventCount],
        ['Observations', (snapshot.Observations || []).reduce((sum, item) => sum + item.Count, 0)]
      ];
      document.getElementById('metrics').innerHTML = items.map(([label, value]) => `
        <div class="panel metric">
          <span>${label}</span>
          <strong>${fmt.format(value || 0)}</strong>
        </div>
      `).join('');
    }

    function renderCapture(capture) {
      if (!capture) {
        document.getElementById('capture').innerHTML = '';
        return;
      }

      const items = [
        ['Packets', capture.Packets],
        ['UDP Packets', capture.UdpPackets],
        ['Photon Candidates', capture.PhotonCandidates],
        ['Parser Errors', capture.ParserErrors, capture.ParserErrors > 0 ? 'error' : '']
      ];

      document.getElementById('capture').innerHTML = items.map(([label, value, state]) => `
        <div class="panel metric ${state || ''}">
          <span>${label}</span>
          <strong>${fmt.format(value || 0)}</strong>
        </div>
      `).join('');
    }

    function renderSession(session) {
      if (!session) {
        document.getElementById('session').innerHTML = '<div class="empty">No session summary in this snapshot.</div>';
        return;
      }

      const items = [
        ['Fame Gained', session.FameGained],
        ['Silver Gained', session.SilverGained],
        ['Silver Looted', session.SilverLooted],
        ['Items Looted', session.ItemsLooted],
        ['Loot Objects', session.LootObjectsSeen],
        ['Harvested Resources', session.HarvestedResources],
        ['Harvest Finishes', session.HarvestFinishedActions],
        ['Harvest Starts', session.HarvestStartedActions]
      ];

      document.getElementById('session').innerHTML = items.map(([label, value]) => `
        <div class="panel metric">
          <span>${label}</span>
          <strong>${fmt.format(Math.round(value || 0))}</strong>
        </div>
      `).join('');
    }

    function renderGathering(session) {
      if (!session) {
        document.getElementById('gathering').innerHTML = '<div class="empty">No gathering data in this snapshot.</div>';
        return;
      }

      const standard = session.HarvestedStandardResources || 0;
      const bonus = session.HarvestedBonusResources || 0;
      const premium = session.HarvestedPremiumResources || 0;
      const total = session.HarvestedResources || standard + bonus + premium;
      const finishes = session.HarvestFinishedActions || 0;
      const starts = session.HarvestStartedActions || 0;

      document.getElementById('gathering').innerHTML = `
        <div class="stat-strip">
          ${renderChip('Total', total)}
          ${renderChip('Standard', standard)}
          ${renderChip('Bonus', bonus)}
          ${renderChip('Premium', premium)}
          ${renderChip('Processes', finishes)}
          ${renderChip('Started', starts)}
        </div>
        <div class="breakdown">
          ${renderBreakdown('Standard', standard, '#587f5d')}
          ${renderBreakdown('Bonus', bonus, '#bb7a22')}
          ${renderBreakdown('Premium', premium, '#2f6fa3')}
        </div>
      `;
    }

    function renderChip(label, value) {
      return `
        <div class="stat-chip">
          <span>${escapeHtml(label)}</span>
          <strong>${fmt.format(Math.round(value || 0))}</strong>
        </div>
      `;
    }

    function renderBreakdown(label, value, color) {
      return `
        <div class="breakdown-row">
          <span class="swatch" style="background:${color}"></span>
          <span>${escapeHtml(label)}</span>
          <strong>${fmt.format(Math.round(value || 0))}</strong>
        </div>
      `;
    }

    function renderSignals(signals) {
      document.getElementById('signals').innerHTML = signals.map(signal => `
        <div class="signal ${signal.Observed ? 'on' : ''}">
          <span class="dot"></span>
          <span>${escapeHtml(signal.Name)}</span>
        </div>
      `).join('');
    }

    function renderPacketTable(id, rows) {
      const top = rows.slice(0, 15);
      document.getElementById(id).innerHTML = `
        <thead><tr><th>Packet</th><th class="num">Count</th></tr></thead>
        <tbody>
          ${top.map(row => `
            <tr>
              <td>${escapeHtml(row.Name || `Code ${row.Code}`)}</td>
              <td class="num">${fmt.format(row.Count || 0)}</td>
            </tr>
          `).join('')}
        </tbody>
      `;
    }

    function renderObservations(rows) {
      document.getElementById('observations').innerHTML = `
        <thead><tr><th>Kind</th><th>Name</th><th class="num">Count</th><th class="num">Total</th></tr></thead>
        <tbody>
          ${rows.map(row => `
            <tr>
              <td>${escapeHtml(row.Kind)}</td>
              <td>${escapeHtml(row.Name)}</td>
              <td class="num">${fmt.format(row.Count || 0)}</td>
              <td class="num">${Math.abs(row.Total || 0) > 0.0001 ? fmt.format(row.Total) : ''}</td>
            </tr>
          `).join('')}
        </tbody>
      `;
    }

    function escapeHtml(value) {
      return String(value ?? '').replace(/[&<>"']/g, char => ({
        '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
      }[char]));
    }

    loadSnapshot();
    setInterval(loadSnapshot, 5000);
  </script>
</body>
</html>
""";
}
