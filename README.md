# 1️⃣🐝🏎️ The One Billion Row Challenge

*C# version!*

Based on the original one billion row challenge: https://www.morling.dev/blog/one-billion-row-challenge/.

## Benchmarks

I am running these tests on my home machine, an `i5-14600` with 32 GB of DDR5 RAM and an M.2 SSD 
on Arch Linux. Each test is run 5 times after each other.

- Fastest Java submission by thomaswue (GraalVM native image):
  ```
  0.00s user 0.01s system 1% cpu 0.701 total
  0.00s user 0.01s system 1% cpu 0.676 total
  0.00s user 0.00s system 0% cpu 0.610 total
  0.00s user 0.01s system 1% cpu 0.676 total
  0.00s user 0.01s system 1% cpu 0.635 total
  ```
  
- My C# implementation:
  ```
  31.36s user 0.36s system 1817% cpu 1.746 total
  30.30s user 0.37s system 1685% cpu 1.820 total
  31.56s user 0.36s system 1836% cpu 1.738 total
  31.62s user 0.38s system 1782% cpu 1.795 total
  31.06s user 0.37s system 1756% cpu 1.789 total
  ```
  
My implementation is substantially slower, however I am particularly happy about the simplicity and actual readability
of my version. For once, it's just below 300 lines for my C# impl (vs. the 433 Java lines from thomaswue). For seconds,
the code is written without any "tricks" (with the sole exception of a custom, small hashing function). It reads as
standard C# code, and not the mess of assignments and seemingly random math stuff that's done in a more optimized
solution, so I am pretty happy about that.

I did not follow the exact formatting rules you are supposed to, simply for styling reasons. This project is not
a submission, it is simply a fun side project I've done after talking with a friend (who incidentally did a slightly
faster implementation than mine in pure C).

## Implementation details

I don't think there's much to say here. I load the file with `MemoryMappedFile` and then configure worker threads
to look at equally-sized segments of the file, and just parse it byte-by-byte. I try to avoid any allocation
during parsing, operating purely on the already in-memory bytes using a `ReadOnlySpan<byte>` (this is done with a
direct memory pointer, which in C# requires an `unsafe` block). I hash the city name, and put everything into a
standard C# `Dictionary`. Each thread returns its own `Dictionary<ulong, Data>`, which I then simply combine into
a single one.

I completely avoid any and all floating-point calculations, instead operating purely on integers. The resulting
output might be wrong by `0.1` value due to difference in rounding a standard floating point number and my simple
cut-off mechanism, but I am not bothered by that. This is a project for fun to see, how fast I can parse
a ginormous file, not to adhere to every single rule!

In essence, the implementation is similar to a standard C implementation using `mmap` and some regular map. But hey,
at least the C# variant is portable!

It does however consume an incredible amount of RAM (a nice 10.52 GB in fact). I actually do not know what happens if you
try and run this with less memory available (my personal guess is it just throttles execution), but it certainly
makes use of all available resources.

## Compiling

Ensure you have **.NET 10** installed on your system. There's a very good chance this would compile on lower
.NET versions as well, but I simply chose .NET 10 when initially creating the project. If you must, I won't
stop you from experimenting with the version.

To compile the solution from the cmd line, run the following command:
```bash
dotnet build --configuration Release
```

The compiled binary will be present under `/bin/Release/net10.0`, named `1brc-cs(.exe)`.

## Running the program

You can get a binary either by [compiling](#compiling) or by visiting the
[releases tab in GitHub](https://github.com/Strokkur424/1brc-cs/releases).
You need to pass the file path to a `measurements.txt` containing the 1brc measurements. To generate
a measurements file, you can use the instructions provided
[on the official 1brc repository](https://github.com/gunnarmorling/1brc/tree/main#running-the-challenge).

The following requires that `1brc`, `1brc-dll`, and `1brc-cs.runtimeconfig.json` are present in the current folder,
alongside with a `measurements.txt`.
```
./1brc-c measurements.txt
```
