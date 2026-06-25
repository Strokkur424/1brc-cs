using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace _1brc_cs;

class Program
{
    struct Data
    {
        public string Name { get; set; }
        public int Count { get; set; }
        public int Total { get; set; }
        public int Min { get; set; }
        public int Max { get; set; }
    }

    readonly record struct MappedRegion(
        long AlignedOffset,
        long Delta,
        long ViewSize
    )
    {
        public MemoryMappedViewStream OpenStream(MemoryMappedFile mmf)
        {
            MemoryMappedViewStream stream = mmf.CreateViewStream(AlignedOffset, ViewSize, MemoryMappedFileAccess.Read);
            stream.Position = Delta;
            return stream;
        }
    }

    static void Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("No file passed.");
            return;
        }

        Stopwatch watch = Stopwatch.StartNew();

        FileInfo fInfo = new(args[0]);
        using MemoryMappedFile mmf = MemoryMappedFile.CreateFromFile(args[0], FileMode.Open, null, 0, MemoryMappedFileAccess.Read);

        int workerCount = Environment.ProcessorCount;
        long totalFileLength = fInfo.Length;
        long lengthPerThread = totalFileLength / workerCount;

        long lastEndPoint = 0;

        // Split file into multiple threads, each only parsing their own segments.
        Task<Dictionary<ulong, Data>>[] workers = new Task<Dictionary<ulong, Data>>[workerCount];
        for (int i = 0; i < workerCount - 1; i++)
        {
            long end = FindNextEndPosition(mmf, lastEndPoint + lengthPerThread);
            workers[i] = ParseFileSegment(mmf, lastEndPoint, end);
            lastEndPoint = end + 1;
        }

        // The last thread should read the rest.
        workers[workerCount - 1] = ParseFileSegment(mmf, lastEndPoint, totalFileLength);

        // Wait until all workers finish parsing their lines
        Task.WaitAll(workers);

        Dictionary<ulong, Data> finalValuesDictionary = new(10_000);
        foreach (Task<Dictionary<ulong, Data>> worker in workers)
        {
            foreach (KeyValuePair<ulong, Data> keyValuePair in worker.Result)
            {
                AddToDictionary(keyValuePair.Key, keyValuePair.Value, finalValuesDictionary);
            }
        }

        watch.Stop();

        List<Data> dataList = finalValuesDictionary.Values.ToList();
        dataList.Sort((d1, d2) => string.Compare(d1.Name, d2.Name, StringComparison.Ordinal));
        
        foreach (Data data in dataList)
        {
            Console.WriteLine(
                $"\e[0;35m{data.Name}\e[0m: " +
                $"\e[0;36m{MakeNumberNicer(data.Total / data.Count)}\e[0m \e[0;37m/\e[0m " +
                $"\e[0;36m{MakeNumberNicer(data.Max)}\e[0m \e[0;37m/\e[0m " +
                $"\e[0;36m{MakeNumberNicer(data.Min)}\e[0m"
            );
        }

        Console.WriteLine($"\n  \e[1;32mDone!\e[0m \e[0;37m(Took: {watch.ElapsedMilliseconds / 1000} seconds)\e[0m\n");
    }

    private static string MakeNumberNicer(int num)
    {
        if (num is < 10 and > -10)
        {
            return "0." + num;
        }
        
        string asStr = num.ToString();
        return asStr[..^1] + '.' + asStr[^1..];
    }

    private static long FindNextEndPosition(MemoryMappedFile mmf, long offset)
    {
        using MemoryMappedViewStream stream = AlignView(offset, 120).OpenStream(mmf);

        for (long position = 0; position < 120; position++)
        {
            if (stream.ReadByte() == '\n')
            {
                return offset + position;
            }
        }

        throw new IndexOutOfRangeException("Next newline is further away than 120 characters.");
    }

    private static Task<Dictionary<ulong, Data>> ParseFileSegment(MemoryMappedFile mmf, long from, long to) => Task.Run(() =>
    {
        Dictionary<ulong, Data> dictionary = new(capacity: 10_000);

        long segmentLength = to - from;
        using MemoryMappedViewStream stream = AlignView(from, segmentLength).OpenStream(mmf);

        // We use unsafe here because we are directly accessing the internal memory from the memory-mapped file.
        // This is fast, as it avoids allocating any additional data, letting us work on the bytes directly.
        unsafe
        {
            byte* pointer = null;
            stream.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);

            try
            {
                byte* startPointer = pointer + stream.Position;
                ReadOnlySpan<byte> fileSpan = new(startPointer, (int)segmentLength);
                int position = 0;
                while (position < fileSpan.Length)
                {
                    ReadOnlySpan<byte> city = ReadCityName(fileSpan, ref position);
                    int temperatureValue = ReadTemperatureValue(fileSpan, ref position);

                    ulong hash = HashCity(city);
                    ref Data valueRef = ref CollectionsMarshal.GetValueRefOrAddDefault(dictionary, hash, out bool exists);
                    if (exists)
                    {
                        valueRef.Count += 1;
                        valueRef.Total += temperatureValue;
                        if (valueRef.Min > temperatureValue)
                        {
                            valueRef.Min = temperatureValue;
                        }
                        else if (valueRef.Max < temperatureValue)
                        {
                            valueRef.Max = temperatureValue;
                        }
                    }
                    else
                    {
                        valueRef.Name = Encoding.UTF8.GetString(city);
                        valueRef.Count = 1;
                        valueRef.Total = temperatureValue;
                        valueRef.Min = temperatureValue;
                        valueRef.Max = temperatureValue;
                    }
                }
            }
            finally
            {
                stream.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }

        return dictionary;
    });

    private static ReadOnlySpan<byte> ReadCityName(ReadOnlySpan<byte> buffer, ref int position)
    {
        ReadOnlySpan<byte> remaining = buffer.Slice(position);
        int semicolonIndex = remaining.IndexOf((byte)';');
        if (semicolonIndex < 0)
        {
            Console.WriteLine(
                $"No semicolon found!\n" +
                $"position={position}\n" +
                $"remaining.Length={remaining.Length}\n" +
                $"tail='{Encoding.UTF8.GetString(remaining[..Math.Min(100, remaining.Length)])}'");

            throw new InvalidOperationException("Missing semicolon.");
        }

        ReadOnlySpan<byte> citeName = remaining.Slice(0, semicolonIndex);
        position += semicolonIndex + 1;
        return citeName;
    }

    private static int ReadTemperatureValue(ReadOnlySpan<byte> buffer, ref int position)
    {
        bool isNegative = false;
        if (buffer[position] == '-')
        {
            isNegative = true;
            position += 1;
        }

        int result = 0;
        byte numberValue;
        while ((numberValue = buffer[position++]) != '\n')
        {
            result *= 10;
            if (numberValue != '.')
            {
                result += numberValue - '0';
            }
            else
            {
                // It is a dot, so there's one more number, then we exit
                result += buffer[position++] - '0';

                // Consume trailing new line.
                if (position < buffer.Length && buffer[position] == '\n')
                {
                    position++;
                }

                break;
            }
        }

        return isNegative ? -result : result;
    }

    private static ulong HashCity(ReadOnlySpan<byte> city)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;

        ulong hash = offsetBasis;

        foreach (byte b in city)
        {
            hash ^= b;
            hash *= prime;
        }

        return hash;
    }

    private static void AddToDictionary(ulong key, Data parsedValue, Dictionary<ulong, Data> dict)
    {
        ref Data valueRef = ref CollectionsMarshal.GetValueRefOrAddDefault(dict, key, out bool exists);
        if (exists)
        {
            valueRef.Count += parsedValue.Count;
            valueRef.Total += parsedValue.Total;
            if (valueRef.Min > parsedValue.Min)
            {
                valueRef.Min = parsedValue.Min;
            }

            if (valueRef.Max < parsedValue.Max)
            {
                valueRef.Max = parsedValue.Max;
            }
        }
        else
        {
            valueRef.Name = parsedValue.Name;
            valueRef.Count = parsedValue.Count;
            valueRef.Total = parsedValue.Total;
            valueRef.Min = parsedValue.Min;
            valueRef.Max = parsedValue.Max;
        }
    }

    // The OS doesn't exactly like it when you request arbitrary offsets of data. So this method does some math
    // to get the closest aligned bytes.
    private static MappedRegion AlignView(long offset, long requestedSize)
    {
        const long granularity = 4096;

        long alignedOffset = offset & ~(granularity - 1);
        long delta = offset - alignedOffset;
        long viewSize = delta + requestedSize;

        return new MappedRegion(
            alignedOffset,
            delta,
            viewSize
        );
    }
}