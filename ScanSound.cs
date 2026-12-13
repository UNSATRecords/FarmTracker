using System.IO;
using System.Media;

namespace Unsat;

public enum ScanOutcome { Farm, Transfer, Unchanged, Saved, Rejected }

internal static class ScanSound
{
    static readonly SoundPlayer Farm = Create(85,6200,660,990);
    static readonly SoundPlayer Transfer = Create(95,6200,390,390);
    static readonly SoundPlayer Unchanged = Create(55,3200,570);
    static readonly SoundPlayer Saved = Create(175,5700,730);
    static readonly SoundPlayer Rejected = Create(85,6200,520,330);

    public static void Play(ScanOutcome outcome)
    {
        var player=outcome switch
        {
            ScanOutcome.Farm=>Farm,
            ScanOutcome.Transfer=>Transfer,
            ScanOutcome.Unchanged=>Unchanged,
            ScanOutcome.Saved=>Saved,
            _=>Rejected
        };
        player.Play();
    }

    static SoundPlayer Create(int milliseconds,int amplitude,params int[] notes)
    {
        const int rate=24000,gap=rate*30/1000;
        int samples=rate*milliseconds/1000;
        int bytes=(notes.Length*samples+(notes.Length-1)*gap)*sizeof(short);
        var stream=new MemoryStream(44+bytes);
        using(var writer=new BinaryWriter(stream,System.Text.Encoding.ASCII,leaveOpen:true))
        {
            writer.Write("RIFF"u8); writer.Write(36+bytes); writer.Write("WAVEfmt "u8);
            writer.Write(16); writer.Write((short)1); writer.Write((short)1);
            writer.Write(rate); writer.Write(rate*2); writer.Write((short)2); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(bytes);
            for(int j=0;j<notes.Length;j++)
            {
                if(j>0) for(int i=0;i<gap;i++) writer.Write((short)0);
                for(int i=0;i<samples;i++)
                {
                    double envelope=Math.Min(1,Math.Min(i/120d,(samples-1-i)/480d));
                    writer.Write((short)(amplitude*envelope*Math.Sin(2*Math.PI*notes[j]*i/rate)));
                }
            }
        }
        stream.Position=0;
        var player=new SoundPlayer(stream);
        player.Load();
        return player;
    }
}
