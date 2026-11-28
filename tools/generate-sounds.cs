// Synthesizes the launcher's built-in sounds into src/PyroLauncher.Core/Sounds/<pack>/<event>.wav (16-bit mono).
// Everything is generated here from scratch, so there are no third-party samples to license.
//
//   dotnet run tools/generate-sounds.cs                 (from the repository root)
//   dotnet run tools/generate-sounds.cs -- --audition   (also writes artifacts/sound-audition.html)
//
// The output is deterministic: running it again changes nothing unless the recipes below change.

using System.Text;

const int Rate = 44100;

// ---------- what each event "says": notes as (start ms, MIDI note, length ms, loudness) ----------
var events = new (string Id, string Name, double Peak, Note[] Notes)[]
{
    ("click",        "Click",         0.30, [new(0, 81, 40, 1.0)]),
    ("navigate",     "Page switch",   0.28, [new(0, 76, 60, 1.0)]),
    ("toggle",       "Toggle",        0.30, [new(0, 76, 40, 0.8), new(32, 83, 50, 1.0)]),
    ("notification", "Notification",  0.45, [new(0, 76, 150, 0.85), new(90, 81, 220, 1.0)]),
    ("success",      "Success",       0.45, [new(0, 72, 140, 0.8), new(70, 76, 150, 0.85), new(140, 79, 250, 1.0)]),
    ("error",        "Error",         0.45, [new(0, 65, 140, 1.0), new(110, 60, 220, 0.95)]),
    ("launch",       "Game launch",   0.45, [new(0, 67, 160, 0.7), new(80, 72, 170, 0.8), new(160, 76, 190, 0.9), new(240, 79, 260, 1.0)]),
    ("lobby",        "Lobby",         0.42, [new(0, 69, 130, 0.9), new(75, 76, 200, 1.0)]),
};

var packs = new (string Id, string Name, string Description, Func<Note, Random, float[]> Voice)[]
{
    ("soft",    "Soft",    "Clean, rounded tones",           Soft),
    ("bubble",  "Bubble",  "Little rising water pops",       Bubble),
    ("tactile", "Tactile", "Dry, keyboard-like taps",        Tactile),
    ("ember",   "Ember",   "Low, warm and muffled",          Ember),
};

var root = Directory.GetCurrentDirectory();
var output = Path.Combine(root, "src", "PyroLauncher.Core", "Sounds");
if (!Directory.Exists(Path.Combine(root, "src"))) { Console.Error.WriteLine("Run this from the repository root."); return 1; }

var files = new Dictionary<(string, string), byte[]>();
foreach (var pack in packs)
{
    Directory.CreateDirectory(Path.Combine(output, pack.Id));
    foreach (var ev in events)
    {
        var random = new Random(StableSeed(pack.Id + ev.Id));
        var length = ev.Notes.Max(n => n.StartMs + n.Ms);
        var mix = new float[Samples(length + 90)]; // room for a voice's tail
        foreach (var note in ev.Notes)
        {
            var voice = pack.Voice(note, random);
            var start = Samples(note.StartMs);
            for (var i = 0; i < voice.Length && start + i < mix.Length; i++) mix[start + i] += voice[i] * (float)note.Gain;
        }
        var wav = Wav(Finish(mix, ev.Peak));
        File.WriteAllBytes(Path.Combine(output, pack.Id, ev.Id + ".wav"), wav);
        files[(pack.Id, ev.Id)] = wav;
    }
}
Console.WriteLine($"{files.Count} sounds, {files.Values.Sum(f => f.Length) / 1024} KB, in {output}");

if (args.Contains("--audition"))
{
    var page = Path.Combine(root, "artifacts", "sound-audition.html");
    Directory.CreateDirectory(Path.GetDirectoryName(page)!);
    File.WriteAllText(page, Audition());
    Console.WriteLine(page);
}
return 0;

// ---------- voices: one note each ----------

static int Samples(double ms) => (int)(ms * Rate / 1000);
static double Hz(double midi) => 440 * Math.Pow(2, (midi - 69) / 12);

// Linear attack, then an exponential decay that reaches about -35 dB at the end of the note.
static double Envelope(double t, double attack, double length) =>
    t < attack ? t / attack : Math.Exp(-4.0 * (t - attack) / Math.Max(0.001, length - attack));

static float[] Render(Note note, double tail, Func<double, double> sample)
{
    var data = new float[Samples(note.Ms + tail)];
    for (var i = 0; i < data.Length; i++) data[i] = (float)sample((double)i / Rate);
    return data;
}

static float[] Soft(Note n, Random r)
{
    var f = Hz(n.Midi);
    var len = n.Ms / 1000;
    return Render(n, 30, t => Envelope(t, 0.006, len) *
        (Math.Sin(Math.Tau * f * t) + 0.18 * Math.Sin(Math.Tau * 2 * f * t) * Math.Exp(-t * 30)));
}

static float[] Bubble(Note n, Random r)
{
    var f = Hz(n.Midi - 5);
    var len = n.Ms / 1000 * 0.75;
    var phase = 0.0;
    // The pitch sweeps up while the drop "closes"; the phase is accumulated so the sweep stays smooth.
    return Render(n, 10, t =>
    {
        phase += Math.Tau * f * (1 + 0.75 * Math.Min(1, t / len)) / Rate;
        return Envelope(t, 0.008, len) * Math.Sin(phase);
    });
}

static float[] Tactile(Note n, Random r)
{
    var f = Hz(n.Midi - 12);
    var len = n.Ms / 1000;
    // Two-pole band-pass over white noise gives the "tick"; a short low sine underneath gives it a pitch.
    var center = Math.Min(Hz(n.Midi) * 3.2, 6000);
    double low = 0, band = 0;
    var k = 2 * Math.Sin(Math.PI * center / Rate);
    return Render(n, 10, t =>
    {
        var noise = r.NextDouble() * 2 - 1;
        low += k * band;
        var high = noise - low - 0.6 * band;
        band += k * high;
        var tick = band * Math.Exp(-t * 300) * Math.Min(1, t / 0.0005);
        var body = Math.Sin(Math.Tau * f * t) * Envelope(t, 0.002, Math.Min(len, 0.07));
        return 0.75 * tick + 0.65 * body;
    });
}

static float[] Ember(Note n, Random r)
{
    var f = Hz(n.Midi - 12);
    var len = n.Ms / 1000;
    var smooth = 0.0;
    return Render(n, 50, t =>
    {
        smooth += 0.06 * (r.NextDouble() * 2 - 1 - smooth); // muffled noise, like a distant crackle
        return Envelope(t, 0.012, len * 1.1) *
                   (Math.Sin(Math.Tau * f * t) + 0.6 * Math.Sin(Math.Tau * f * 1.004 * t) + 0.22 * Math.Sin(Math.Tau * 2 * f * t))
               + 0.35 * smooth * Math.Exp(-t * 45) * Math.Min(1, t / 0.003);
    });
}

// ---------- output ----------

// Trims the silent tail, sets the peak level and fades the last few milliseconds so nothing clicks.
static float[] Finish(float[] data, double peak)
{
    var max = data.Max(Math.Abs);
    var last = data.Length - 1;
    while (last > 0 && Math.Abs(data[last]) < max * 0.004) last--;
    var result = data[..(last + 1)];
    var gain = (float)(peak / max);
    var fade = Math.Min(Samples(8), result.Length);
    for (var i = 0; i < result.Length; i++)
    {
        result[i] *= gain;
        var left = result.Length - 1 - i;
        if (left < fade) result[i] *= (float)left / fade;
    }
    return result;
}

static byte[] Wav(float[] data)
{
    var ms = new MemoryStream();
    var w = new BinaryWriter(ms);
    w.Write("RIFF"u8);
    w.Write(36 + data.Length * 2);
    w.Write("WAVEfmt "u8);
    w.Write(16);
    w.Write((short)1);          // PCM
    w.Write((short)1);          // mono
    w.Write(Rate);
    w.Write(Rate * 2);
    w.Write((short)2);
    w.Write((short)16);
    w.Write("data"u8);
    w.Write(data.Length * 2);
    foreach (var s in data) w.Write((short)Math.Round(Math.Clamp(s, -1, 1) * 32767));
    return ms.ToArray();
}

static int StableSeed(string s) => s.Aggregate(17, (h, c) => unchecked(h * 31 + c));

// A single self-contained page to compare every sound and tick the favourites.
string Audition()
{
    var html = new StringBuilder("""
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>PyroLauncher sound audition</title>
        <meta name="viewport" content="width=device-width,initial-scale=1">
        <style>
        body{background:#0b0b0b;color:#f4f4f4;font:14px system-ui,sans-serif;margin:24px}
        h1{font-size:20px;margin:0 0 4px} p{color:#a0a0a0;margin:0 0 18px}
        .wrap{overflow-x:auto} table{border-collapse:collapse} th,td{padding:8px 10px;border-bottom:1px solid #262626;text-align:left;white-space:nowrap}
        th small{display:block;color:#959595;font-weight:400}
        button{background:#1d1d1d;color:#f4f4f4;border:1px solid #333;border-radius:7px;padding:7px 14px;cursor:pointer}
        button:hover{background:#2a2a2a} input{accent-color:#ff8a3d;vertical-align:middle;margin-left:8px}
        textarea{width:100%;max-width:640px;height:200px;margin-top:16px;background:#151515;color:#c4c4c4;border:1px solid #262626;border-radius:8px;padding:10px}
        </style></head><body>
        <h1>Sound audition</h1>
        <p>Play a sound with its button and tick the ones you want as presets. A pack's name plays all of its sounds in a row. Your picks are listed below the table.</p>
        <p>Volume <input id="vol" type="range" min="0" max="100" value="60"></p>
        <div class="wrap"><table><tr><th>Event</th>
        """);
    foreach (var p in packs) html.Append($"<th><button onclick=\"playPack('{p.Id}')\">{p.Name}</button><small>{p.Description}</small></th>");
    html.Append("</tr>");
    foreach (var ev in events)
    {
        html.Append($"<tr><td>{ev.Name}</td>");
        foreach (var p in packs)
            html.Append($"<td><button onclick=\"play('{p.Id}','{ev.Id}')\">&#9654; Play</button><input type=\"checkbox\" data-pick=\"{ev.Name}: {p.Name}\" data-ev=\"{ev.Name}\" aria-label=\"{p.Name} {ev.Name}\"></td>");
        html.Append("</tr>");
    }
    html.Append("</table></div><textarea id=\"picks\" readonly placeholder=\"Ticked sounds appear here\"></textarea><script>const S={");
    foreach (var ((pack, ev), wav) in files) html.Append($"'{pack}/{ev}':'{Convert.ToBase64String(wav)}',");
    html.Append("""
        };
        const ids=[...new Set(Object.keys(S).map(k=>k.split('/')[1]))];
        function play(p,e){const a=new Audio('data:audio/wav;base64,'+S[p+'/'+e]);a.volume=document.getElementById('vol').value/100;a.play()}
        function playPack(p){ids.forEach((e,i)=>setTimeout(()=>play(p,e),i*650))}
        document.addEventListener('change',e=>{if(!e.target.dataset.pick)return;
          const by={};document.querySelectorAll('input:checked[data-pick]').forEach(c=>(by[c.dataset.ev]??=[]).push(c.dataset.pick.split(': ')[1]));
          document.getElementById('picks').value=Object.entries(by).map(([k,v])=>k+': '+v.join(', ')).join('\n')});
        </script></body></html>
        """);
    return html.ToString();
}

record Note(double StartMs, double Midi, double Ms, double Gain);
