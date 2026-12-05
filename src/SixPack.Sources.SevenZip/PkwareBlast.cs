namespace SixPack.Sources.SevenZip;

// Altered source. This is a C# translation of blast.c 1.3 (24 Aug 2013), not the original C.
// An invalid Huffman code returns an error instead of indexing off the end of a table.
//
// blast.c -- interface for blast.c
// Copyright (C) 2003, 2012, 2013 Mark Adler
// version 1.3, 24 Aug 2013
//
// This software is provided 'as-is', without any express or implied
// warranty. In no event will the author be held liable for any damages
// arising from the use of this software.
//
// Permission is granted to anyone to use this software for any purpose,
// including commercial applications, and to alter it and redistribute it
// freely, subject to the following restrictions:
//
// 1. The origin of this software must not be misrepresented; you must not
//    claim that you wrote the original software. If you use this software
//    in a product, an acknowledgment in the product documentation would be
//    appreciated but is not required.
// 2. Altered source versions must be plainly marked as such, and must not be
//    misrepresented as being the original software.
// 3. This notice may not be removed or altered from any source distribution.
//
// Mark Adler    madler@alumni.caltech.edu

internal static class PkwareBlast
{
  private const int MaxBits = 13;
  private const int MaxWin = 4096;

  private static readonly short[] LitCount = new short[MaxBits + 1];
  private static readonly short[] LitSymbol = new short[256];
  private static readonly short[] LenCount = new short[MaxBits + 1];
  private static readonly short[] LenSymbol = new short[16];
  private static readonly short[] DistCount = new short[MaxBits + 1];
  private static readonly short[] DistSymbol = new short[64];
  private static readonly Huffman LitCode = new(LitCount, LitSymbol);
  private static readonly Huffman LenCode = new(LenCount, LenSymbol);
  private static readonly Huffman DistCode = new(DistCount, DistSymbol);

  private static readonly byte[] LitLen =
  [
    11, 124, 8, 7, 28, 7, 188, 13, 76, 4, 10, 8, 12, 10, 12, 10, 8, 23, 8,
    9, 7, 6, 7, 8, 7, 6, 55, 8, 23, 24, 12, 11, 7, 9, 11, 12, 6, 7, 22, 5,
    7, 24, 6, 11, 9, 6, 7, 22, 7, 11, 38, 7, 9, 8, 25, 11, 8, 11, 9, 12,
    8, 12, 5, 38, 5, 38, 5, 11, 7, 5, 6, 21, 6, 10, 53, 8, 7, 24, 10, 27,
    44, 253, 253, 253, 252, 252, 252, 13, 12, 45, 12, 45, 12, 61, 12, 45,
    44, 173,
  ];

  private static readonly byte[] LenLen = [2, 35, 36, 53, 38, 23];
  private static readonly byte[] DistLen = [2, 20, 53, 230, 247, 151, 248];
  private static readonly short[] Base = [3, 2, 4, 5, 6, 7, 8, 9, 10, 12, 16, 24, 40, 72, 136, 264];
  private static readonly byte[] Extra = [0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8];

  static PkwareBlast()
  {
    Construct(LitCode, LitLen);
    Construct(LenCode, LenLen);
    Construct(DistCode, DistLen);
  }

  public static byte[] Decompress(ReadOnlySpan<byte> input)
  {
    State state = new(input.ToArray());
    int err;
    try
    {
      err = Decompress(state);
    }
    catch (BlastException ex)
    {
      err = ex.Code;
    }

    if (err == 0 && state.Next > 0)
    {
      state.Written.Write(state.Output, 0, state.Next);
    }

    if (err != 0)
    {
      throw new InvalidOperationException($"Could not expand InstallShield data ({err}).");
    }

    return state.Written.ToArray();
  }

  private static int Decompress(State state)
  {
    int lit = Bits(state, 8);
    if (lit > 1)
    {
      return -1;
    }

    int dict = Bits(state, 8);
    if (dict < 4 || dict > 6)
    {
      return -2;
    }

    while (true)
    {
      if (Bits(state, 1) != 0)
      {
        int symbol = Decode(state, LenCode);
        if (symbol < 0)
        {
          return symbol;
        }

        int len = Base[symbol] + Bits(state, Extra[symbol]);
        if (len == 519)
        {
          return 0;
        }

        symbol = len == 2 ? 2 : dict;
        int dist = Decode(state, DistCode);
        if (dist < 0)
        {
          return dist;
        }

        dist = (dist << symbol) + Bits(state, symbol);
        dist++;
        if (state.First && dist > state.Next)
        {
          return -3;
        }

        do
        {
          int to = state.Next;
          int from = to - dist;
          int copy = MaxWin;
          if (state.Next < dist)
          {
            from += copy;
            copy = dist;
          }

          copy -= state.Next;
          if (copy > len)
          {
            copy = len;
          }

          len -= copy;
          state.Next += copy;
          do
          {
            state.Output[to++] = state.Output[from++];
          }
          while (--copy != 0);

          if (state.Next == MaxWin)
          {
            state.Written.Write(state.Output, 0, state.Next);
            state.Next = 0;
            state.First = false;
          }
        }
        while (len != 0);
      }
      else
      {
        int symbol = lit != 0 ? Decode(state, LitCode) : Bits(state, 8);
        if (symbol < 0)
        {
          return symbol;
        }

        state.Output[state.Next++] = (byte)symbol;
        if (state.Next == MaxWin)
        {
          state.Written.Write(state.Output, 0, state.Next);
          state.Next = 0;
          state.First = false;
        }
      }
    }
  }

  private static int Bits(State state, int need)
  {
    int val = state.BitBuf;
    while (state.BitCnt < need)
    {
      if (state.Left == 0)
      {
        throw new BlastException(2);
      }

      val |= state.Input[state.InIndex++] << state.BitCnt;
      state.Left--;
      state.BitCnt += 8;
    }

    state.BitBuf = val >> need;
    state.BitCnt -= need;
    return val & ((1 << need) - 1);
  }

  private static int Decode(State state, Huffman huffman)
  {
    int bitbuf = state.BitBuf;
    int left = state.BitCnt;
    int code = 0;
    int first = 0;
    int index = 0;
    int len = 1;
    int next = 1;
    while (true)
    {
      while (left-- != 0)
      {
        code |= (bitbuf & 1) ^ 1;
        bitbuf >>= 1;
        int count = huffman.Count[next++];
        if (code < first + count)
        {
          state.BitBuf = bitbuf;
          state.BitCnt = (state.BitCnt - len) & 7;
          return huffman.Symbol[index + (code - first)];
        }

        index += count;
        first += count;
        first <<= 1;
        code <<= 1;
        len++;
      }

      left = (MaxBits + 1) - len;
      if (left == 0)
      {
        break;
      }

      if (state.Left == 0)
      {
        throw new BlastException(2);
      }

      bitbuf = state.Input[state.InIndex++];
      state.Left--;
      if (left > 8)
      {
        left = 8;
      }
    }

    return -9;
  }

  private static void Construct(Huffman huffman, byte[] rep)
  {
    short[] length = new short[256];
    int n = rep.Length;
    int cursor = 0;
    int symbol = 0;
    do
    {
      int len = rep[cursor++];
      int left = (len >> 4) + 1;
      len &= 15;
      do
      {
        length[symbol++] = (short)len;
      }
      while (--left != 0);
    }
    while (--n != 0);

    n = symbol;
    for (int len = 0; len <= MaxBits; len++)
    {
      huffman.Count[len] = 0;
    }

    for (symbol = 0; symbol < n; symbol++)
    {
      huffman.Count[length[symbol]]++;
    }

    if (huffman.Count[0] == n)
    {
      return;
    }

    int remain = 1;
    for (int len = 1; len <= MaxBits; len++)
    {
      remain <<= 1;
      remain -= huffman.Count[len];
      if (remain < 0)
      {
        return;
      }
    }

    short[] offs = new short[MaxBits + 1];
    offs[1] = 0;
    for (int len = 1; len < MaxBits; len++)
    {
      offs[len + 1] = (short)(offs[len] + huffman.Count[len]);
    }

    for (symbol = 0; symbol < n; symbol++)
    {
      if (length[symbol] != 0)
      {
        huffman.Symbol[offs[length[symbol]]++] = (short)symbol;
      }
    }
  }

  private sealed class Huffman(short[] count, short[] symbol)
  {
    public short[] Count { get; } = count;

    public short[] Symbol { get; } = symbol;
  }

  private sealed class State(byte[] input)
  {
    public byte[] Input { get; } = input;

    public int InIndex { get; set; }

    public int Left { get; set; } = input.Length;

    public int BitBuf { get; set; }

    public int BitCnt { get; set; }

    public byte[] Output { get; } = new byte[MaxWin];

    public int Next { get; set; }

    public bool First { get; set; } = true;

    public MemoryStream Written { get; } = new();
  }

  private sealed class BlastException(int code) : Exception
  {
    public int Code { get; } = code;
  }
}

internal static class InstallShieldSignatures
{
  public static ReadOnlySpan<byte> Z => ZBytes;

  public static ReadOnlySpan<byte> Installer => InstallerBytes;

  private static readonly byte[] ZBytes = [0x13, 0x5D, 0x65, 0x8C, 0x3A, 0x01, 0x02, 0x00];

  private static readonly byte[] InstallerBytes = [0x2A, 0xAB, 0x79, 0xD8, 0x00, 0x01];

  public static bool StartsWith(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
  {
    return data.Length >= signature.Length && data.Slice(0, signature.Length).SequenceEqual(signature);
  }
}
