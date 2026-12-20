using System;
using System.IO;
using System.Text;

namespace QingLu
{
    // The MF sink places moov after the video. Only add the BT.709
    // sample description here. The encoder receives consecutive 30 fps timestamps.
    internal sealed class Timeline
    {
        byte[] movie;

        static uint Read32(byte[] data, int p)
        {
            return (uint)(data[p]<<24 | data[p+1]<<16 | data[p+2]<<8 | data[p+3]);
        }
        static void Write32(byte[] data, int p, long value)
        {
            uint v = checked((uint)value);
            data[p]=(byte)(v>>24); data[p+1]=(byte)(v>>16);
            data[p+2]=(byte)(v>>8); data[p+3]=(byte)v;
        }
        static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("无法读取 MP4 视频元数据。");
        }
        int Child(int parent, string name)
        {
            int end = parent + (int)Read32(movie, parent);
            for (int p = parent+8; p+8<=end; )
            {
                int size = (int)Read32(movie,p);
                Require(size >= 8 && size <= end-p);
                if (Encoding.ASCII.GetString(movie,p+4,4) == name) return p;
                p += size;
            }
            throw new InvalidDataException("MP4 缺少 " + name);
        }

        // Several encoders omit the source colorimetry in their AVC stream.
        // Mark the sample entry explicitly so players use the same matrix as the GPU.
        void AddColor(int trak, int mdia, int minf, int stbl)
        {
            int stsd = Child(stbl,"stsd");
            int entry = stsd+16;
            int end = entry+checked((int)Read32(movie,entry));
            if (Read32(movie,stsd+12)!=1 || Encoding.ASCII.GetString(movie,entry+4,4)!="avc1" ||
                end!=stsd+Read32(movie,stsd)) return;
            for (int p=entry+86; p+8<=end; )
            {
                int size=(int)Read32(movie,p);
                if (size<8 || size>end-p || Encoding.ASCII.GetString(movie,p+4,4)=="colr") return;
                p+=size;
            }
            byte[] colr = {0,0,0,19, 99,111,108,114, 110,99,108,120, 0,1, 0,1, 0,1, 0};
            int tail=movie.Length-end;
            Array.Resize(ref movie,movie.Length+colr.Length);
            Array.Copy(movie,end,movie,end+colr.Length,tail);
            Array.Copy(colr,0,movie,end,colr.Length);
            foreach (int box in new int[]{0,trak,mdia,minf,stbl,stsd,entry})
                Write32(movie,box,Read32(movie,box)+colr.Length);
        }

        public void Apply(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            using (var reader = new BinaryReader(file))
            {
                long start;
                while (true)
                {
                    start = file.Position;
                    byte[] header = reader.ReadBytes(8);
                    Require(header.Length == 8);
                    long length = Read32(header, 0);
                    if (length == 1)
                    {
                        var ext = reader.ReadBytes(8);
                        length = ((long)Read32(ext,0)<<32) | Read32(ext,4);
                    }
                    Require(length >= 8 && length <= file.Length-start);
                    if (Encoding.ASCII.GetString(header,4,4) == "moov")
                    {
                        Require(start+length == file.Length && length <= int.MaxValue);
                        file.Position = start;
                        movie = reader.ReadBytes((int)length);
                        Require(Read32(movie,0)==length);
                        break;
                    }
                    file.Position = start+length;
                }
                int trak = Child(0,"trak");
                int mdia = Child(trak,"mdia"), minf = Child(mdia,"minf");
                int stbl = Child(minf,"stbl");
                AddColor(trak,mdia,minf,stbl);
                file.Position = start;
                file.Write(movie,0,movie.Length);
            }
        }
    }
}
