namespace WinDvb.Core.Radio;

/// <summary>
/// Full IEC 62106 / RBDS FM RDS decoder (57 kHz BPSK 1187.5 bps).
/// Architecture (matching redsea / gr-rds):
/// - Coherent 57 kHz downconversion (3x 19 kHz stereo pilot when locked, NCO fallback on mono)
/// - Decimation 192 kHz -> 12 kHz + linear-phase 15-tap 2.4 kHz FIR (zero group-delay distortion)
/// - Complex Manchester (bi-phase) matched filter (eliminates half-bit ambiguity completely)
/// - Symbol-rate BPSK Costas loop + early-late peak timing tracker
/// - Differential decoding + IEC 62106 CRC-10 syndrome sync (Blocks A/B/C/C'/D)
/// - Full decoding of PI, PS, RT (2A/2B), PTY, TP/TA, MS, Stereo DI, AF (0A), and CT (4A).
/// </summary>
public sealed class RdsDecoder
{
    private const double RdsBitRate = 1187.5;
    private const double BaseSampleRate = 192_000.0;
    private const int Decim = 16; // 192,000 / 16 = 12,000 Hz
    private const double RdsSampleRate = BaseSampleRate / Decim; // 12,000 Hz
    private const double SamplesPerBit = RdsSampleRate / RdsBitRate; // 10.1052631579

    // IEC 62106 CRC-10 generator: x^10 + x^8 + x^7 + x^5 + x^4 + x^3 + 1
    private const uint Poly = 0x5B9;
    private static readonly ushort[] OffsetSyndrome = [0x0FC, 0x198, 0x168, 0x1B4, 0x350]; // A, B, C, D, C'
    // Precomputed single-bit error syndromes for 26-bit IEC 62106 FEC (recovers 1-bit noise flips!)
    private static readonly Dictionary<ushort, int> SingleBitErrorPos = BuildSingleBitErrorTable();

    private static Dictionary<ushort, int> BuildSingleBitErrorTable()
    {
        var map = new Dictionary<ushort, int>(26);
        for (int bit = 0; bit < 26; bit++)
        {
            ushort syn = ComputeSyndrome(1u << bit);
            map[syn] = bit;
        }
        return map;
    }

    private static readonly string[] PtyEuNames =
    [
        "None", "News", "Current Affairs", "Information", "Sport", "Education", "Drama", "Culture",
        "Science", "Varied", "Pop Music", "Rock Music", "Easy Listening", "Light Classical",
        "Serious Classical", "Other Music", "Weather", "Finance", "Children's", "Social Affairs",
        "Religion", "Phone-In", "Travel", "Leisure", "Jazz Music", "Country Music",
        "National Music", "Oldies Music", "Folk Music", "Documentary", "Alarm Test", "Alarm"
    ];

    // 15-tap linear-phase 2.4 kHz LPF at 12 kHz (rejects 38 kHz L-R spillover, preserves 1187.5 Hz Manchester lobe)
    private const int FirLen = 15;
    private static readonly double[] LpfTaps = DesignLowPass(FirLen, 2400.0 / RdsSampleRate);

    // 57 kHz NCO + decimation
    private double _nco57Phase;
    private const double Nco57Inc = 2.0 * Math.PI * 57_000.0 / BaseSampleRate;
    private double _accI, _accQ;
    private int _decimCount;

    // 12 kHz FIR history
    private readonly double[] _firHistI = new double[FirLen];
    private readonly double[] _firHistQ = new double[FirLen];
    private int _firPos;

    // 10-sample complex Manchester matched filter ring buffer (+1,+1,+1,+1,+1,-1,-1,-1,-1,-1)
    private const int MfLen = 10;
    private readonly double[] _mfRingI = new double[MfLen];
    private readonly double[] _mfRingQ = new double[MfLen];
    private int _mfPos;

    // Early/On-time/Late matched-filter complex outputs for symbol timing & Costas loop
    private double _mfPrevI, _mfPrevQ;
    private double _mfCurrI, _mfCurrQ;
    private double _symTimer;
    private bool _pendingDecision;
    private double _decI, _decQ;
    private double _earlyMag;

    // Symbol-rate BPSK Costas loop
    private double _costasPhase;
    private double _costasFreq;
    private int _prevDiffBit;

    // Group/Block synchronization
    private uint _shiftReg;
    private bool _synced;
    private int _expectedBlock;
    private int _bitsSinceSync;
    private int _goodBlockStreak;
    private int _badBlockStreak;
    private readonly ushort[] _groupBlocks = new ushort[4];
    private readonly bool[] _groupBlockValid = new bool[4];

    // Decoded RDS state
    private readonly object _stateLock = new();
    private ushort _pi;
    private int _piVotes;
    private readonly char[] _psChars = new string(' ', 8).ToCharArray();
    private readonly char[] _psPending = new string(' ', 8).ToCharArray();
    private int _psMask;
    private readonly int[] _psConfidence = new int[4];
    private int _acqCandidateBlk = -1;
    private int _acqBitsLeft;
    private readonly char[] _rtChars = new string(' ', 64).ToCharArray();
    private int _rtAbFlag = -1;
    private int _pty;
    private bool _tp, _ta, _ms = true, _stereoFlag;
    private string _clockTimeUtc = "";
    private readonly SortedSet<double> _afMhz = [];
    private long _goodGroups;
    private long _badBlocks;
    private int _recentGood;
    private int _recentTotal;

    public void Reset()
    {
        _accI = _accQ = 0;
        _decimCount = 0;
        Array.Clear(_firHistI);
        Array.Clear(_firHistQ);
        _firPos = 0;
        Array.Clear(_mfRingI);
        Array.Clear(_mfRingQ);
        _mfPos = 0;
        _mfPrevI = _mfPrevQ = _mfCurrI = _mfCurrQ = 0;
        _symTimer = 0;
        _pendingDecision = false;
        _costasPhase = 0;
        _costasFreq = 0;
        _prevDiffBit = 0;
        _shiftReg = 0;
        _synced = false;
        _expectedBlock = 0;
        _bitsSinceSync = 0;
        _goodBlockStreak = 0;
        _badBlockStreak = 0;
        _acqCandidateBlk = -1;
        _acqBitsLeft = 0;
        Array.Clear(_groupBlockValid);

        lock (_stateLock)
        {
            _pi = 0;
            _piVotes = 0;
            Array.Fill(_psChars, ' ');
            Array.Fill(_psPending, ' ');
            _psMask = 0;
            Array.Clear(_psConfidence);
            Array.Fill(_rtChars, ' ');
            _rtAbFlag = -1;
            _pty = 0;
            _tp = _ta = _stereoFlag = false;
            _ms = true;
            _clockTimeUtc = "";
            _afMhz.Clear();
            _goodGroups = 0;
            _badBlocks = 0;
            _recentGood = 0;
            _recentTotal = 0;
        }
    }

    public void ProcessMpxSample(float mpx, double pilotPhase19k, bool pilotLocked)
    {
        double carrierPhase;
        if (pilotLocked)
        {
            carrierPhase = 3.0 * pilotPhase19k;
            _nco57Phase = carrierPhase;
        }
        else
        {
            _nco57Phase += Nco57Inc;
            if (_nco57Phase >= 2.0 * Math.PI) _nco57Phase -= 2.0 * Math.PI;
            carrierPhase = _nco57Phase;
        }

        _accI += mpx * Math.Cos(carrierPhase);
        _accQ += mpx * Math.Sin(carrierPhase);
        _decimCount++;
        if (_decimCount < Decim) return;

        double rawI = _accI * (2.0 / Decim);
        double rawQ = _accQ * (2.0 / Decim);
        _accI = _accQ = 0;
        _decimCount = 0;

        // 15-tap linear-phase 2.4 kHz FIR at 12 kHz
        _firHistI[_firPos] = rawI;
        _firHistQ[_firPos] = rawQ;
        _firPos++;
        if (_firPos >= FirLen) _firPos = 0;

        double fi = 0, fq = 0;
        int p = _firPos;
        for (int k = 0; k < FirLen; k++)
        {
            if (--p < 0) p = FirLen - 1;
            double tap = LpfTaps[k];
            fi += _firHistI[p] * tap;
            fq += _firHistQ[p] * tap;
        }

        // Complex 10-sample Manchester matched filter: (older 5 samples) - (newer 5 samples)
        _mfRingI[_mfPos] = fi;
        _mfRingQ[_mfPos] = fq;
        _mfPos++;
        if (_mfPos >= MfLen) _mfPos = 0;

        double mfI = 0, mfQ = 0;
        int mp = _mfPos;
        for (int k = 0; k < MfLen; k++)
        {
            // k=0..4 are oldest 5 samples (+1), k=5..9 are newest 5 samples (-1)
            double s = k < 5 ? 1.0 : -1.0;
            mfI += _mfRingI[mp] * s;
            mfQ += _mfRingQ[mp] * s;
            mp++;
            if (mp >= MfLen) mp = 0;
        }

        _mfPrevI = _mfCurrI;
        _mfPrevQ = _mfCurrQ;
        _mfCurrI = mfI;
        _mfCurrQ = mfQ;

        // If previous sample was the symbol instant, this sample is the "late" sample for early-late peak tracking
        if (_pendingDecision)
        {
            _pendingDecision = false;
            double lateMag = Math.Sqrt(mfI * mfI + mfQ * mfQ);
            double peakMag = Math.Sqrt(_decI * _decI + _decQ * _decQ) + 1e-6;
            // If late > early, peak is slightly later -> slow down timer (subtract from _symTimer)
            double tErr = (lateMag - _earlyMag) / peakMag;
            _symTimer -= Math.Clamp(tErr * 0.45, -0.35, 0.35);

            // Symbol-rate BPSK Costas loop (10x higher SNR than sample-rate)
            double cosC = Math.Cos(_costasPhase);
            double sinC = Math.Sin(_costasPhase);
            double rotI = _decI * cosC + _decQ * sinC;
            double rotQ = -_decI * sinC + _decQ * cosC;

            double pErr = (rotI * rotQ) / (rotI * rotI + rotQ * rotQ + 1e-6);
            pErr = Math.Clamp(pErr, -0.5, 0.5);
            _costasFreq = Math.Clamp(_costasFreq + 0.004 * pErr, -0.15, 0.15);
            _costasPhase += _costasFreq + 0.18 * pErr;
            if (_costasPhase > Math.PI) _costasPhase -= 2.0 * Math.PI;
            else if (_costasPhase < -Math.PI) _costasPhase += 2.0 * Math.PI;

            int rawBit = rotI >= 0 ? 1 : 0;
            int decodedBit = rawBit ^ _prevDiffBit;
            _prevDiffBit = rawBit;
            PushBit(decodedBit);
        }

        _symTimer += 1.0;
        if (_symTimer >= SamplesPerBit)
        {
            _symTimer -= SamplesPerBit;
            _decI = _mfCurrI;
            _decQ = _mfCurrQ;
            _earlyMag = Math.Sqrt(_mfPrevI * _mfPrevI + _mfPrevQ * _mfPrevQ);
            _pendingDecision = true;
        }
    }

    private void PushBit(int bit)
    {
        _shiftReg = ((_shiftReg << 1) | (uint)(bit & 1)) & 0x03FFFFFFu;

        if (!_synced)
        {
            if (_acqCandidateBlk >= 0)
            {
                _acqBitsLeft--;
                if (_acqBitsLeft > 0) return;

                ushort syn2 = ComputeSyndrome(_shiftReg);
                int expBlk = (_acqCandidateBlk + 1) & 3;
                bool match2 = (expBlk == 2)
                    ? (syn2 == OffsetSyndrome[2] || syn2 == OffsetSyndrome[4])
                    : (syn2 == OffsetSyndrome[expBlk]);
                if (match2)
                {
                    _synced = true;
                    _expectedBlock = (expBlk + 1) & 3;
                    _bitsSinceSync = 0;
                    _goodBlockStreak = 2;
                    _badBlockStreak = 0;
                    _groupBlocks[expBlk] = (ushort)((_shiftReg >> 10) & 0xFFFF);
                    _groupBlockValid[expBlk] = true;
                    _acqCandidateBlk = -1;
                    return;
                }
                _acqCandidateBlk = -1;
            }

            ushort syn = ComputeSyndrome(_shiftReg);
            int matchedBlk = syn == OffsetSyndrome[0] ? 0
                           : syn == OffsetSyndrome[1] ? 1
                           : (syn == OffsetSyndrome[2] || syn == OffsetSyndrome[4]) ? 2
                           : syn == OffsetSyndrome[3] ? 3 : -1;
            if (matchedBlk >= 0)
            {
                // Require 2 consecutive 0-error blocks at exact 26-bit spacing before locking
                _acqCandidateBlk = matchedBlk;
                _acqBitsLeft = 26;
                Array.Clear(_groupBlockValid);
                _groupBlocks[matchedBlk] = (ushort)((_shiftReg >> 10) & 0xFFFF);
                _groupBlockValid[matchedBlk] = true;
            }
            return;
        }

        _bitsSinceSync++;
        if (_bitsSinceSync < 26) return;
        _bitsSinceSync = 0;

        uint rawBlock = _shiftReg;
        ushort s = ComputeSyndrome(rawBlock);
        bool valid = CheckOrCorrectBlock(ref rawBlock, s, _expectedBlock);

        lock (_stateLock)
        {
            _recentTotal++;
            if (valid) _recentGood++;
            else _badBlocks++;

            if (_recentTotal > 80)
            {
                _recentTotal /= 2;
                _recentGood /= 2;
            }
        }

        if (valid)
        {
            _goodBlockStreak++;
            _badBlockStreak = 0;
            _groupBlocks[_expectedBlock] = (ushort)((rawBlock >> 10) & 0xFFFF);
            _groupBlockValid[_expectedBlock] = true;

            if (_expectedBlock == 0 && _goodBlockStreak >= 2)
            {
                lock (_stateLock)
                {
                    if (_pi == _groupBlocks[0]) _piVotes++;
                    else if (_piVotes <= 1) { _pi = _groupBlocks[0]; _piVotes = 1; }
                    else _piVotes--;
                }
            }
        }
        else
        {
            _badBlockStreak++;
            _groupBlockValid[_expectedBlock] = false;
            if (_badBlockStreak >= 18)
            {
                _synced = false;
                _goodBlockStreak = 0;
                return;
            }
        }

        if (_expectedBlock == 3)
        {
            if (_groupBlockValid[0] && _groupBlockValid[1])
                DecodeGroup();
            Array.Clear(_groupBlockValid);
            _expectedBlock = 0;
        }
        else
        {
            _expectedBlock++;
        }
    }

    private void DecodeGroup()
    {
        ushort a = _groupBlocks[0];
        ushort b = _groupBlocks[1];
        ushort c = _groupBlocks[2];
        ushort d = _groupBlocks[3];
        bool cOk = _groupBlockValid[2];
        bool dOk = _groupBlockValid[3];

        int groupType = (b >> 12) & 0x0F;
        bool versionB = ((b >> 11) & 1) != 0;
        bool tp = ((b >> 10) & 1) != 0;
        int pty = (b >> 5) & 0x1F;

        lock (_stateLock)
        {
            _goodGroups++;
            if (_pi == 0 || _pi == a)
            {
                _pi = a;
                _piVotes = Math.Min(_piVotes + 1, 10);
            }
            _tp = tp;
            _pty = pty;

            if (groupType == 0)
            {
                _ta = ((b >> 4) & 1) != 0;
                _ms = ((b >> 3) & 1) != 0;
                int diBit = (b >> 2) & 1;
                int seg = b & 0x03;
                if (seg == 3) _stereoFlag = diBit != 0;

                if (!versionB && cOk)
                {
                    AddAfCode((c >> 8) & 0xFF);
                    AddAfCode(c & 0xFF);
                }

                if (dOk)
                {
                    char c1 = SanitizeRdsChar((byte)(d >> 8));
                    char c2 = SanitizeRdsChar((byte)(d & 0xFF));
                    int idx = seg * 2;
                    _psPending[idx] = c1;
                    _psPending[idx + 1] = c2;
                    _psMask |= (1 << seg);
                    if (_psConfidence[seg] == 0)
                    {
                        _psChars[idx] = c1;
                        _psChars[idx + 1] = c2;
                        _psConfidence[seg] = 1;
                    }
                    // Commit full 8-char PS atomically once all 4 segments arrive (clean Dynamic PS!)
                    if (_psMask == 0x0F)
                    {
                        Array.Copy(_psPending, _psChars, 8);
                        _psMask = 0;
                        for (int s = 0; s < 4; s++) _psConfidence[s] = 2;
                    }
                }
            }
            else if (groupType == 2)
            {
                int ab = (b >> 4) & 1;
                if (_rtAbFlag != -1 && _rtAbFlag != ab)
                    Array.Fill(_rtChars, ' ');
                _rtAbFlag = ab;

                int seg = b & 0x0F;
                if (!versionB)
                {
                    int idx = seg * 4;
                    if (cOk && idx + 1 < 64)
                    {
                        byte b0 = (byte)(c >> 8), b1 = (byte)(c & 0xFF);
                        _rtChars[idx] = SanitizeRdsChar(b0);
                        if (b0 == 0x0D) Array.Fill(_rtChars, ' ', idx, 64 - idx);
                        else
                        {
                            _rtChars[idx + 1] = SanitizeRdsChar(b1);
                            if (b1 == 0x0D) Array.Fill(_rtChars, ' ', idx + 1, 64 - (idx + 1));
                        }
                    }
                    if (dOk && idx + 3 < 64)
                    {
                        byte b2 = (byte)(d >> 8), b3 = (byte)(d & 0xFF);
                        _rtChars[idx + 2] = SanitizeRdsChar(b2);
                        if (b2 == 0x0D) Array.Fill(_rtChars, ' ', idx + 2, 64 - (idx + 2));
                        else
                        {
                            _rtChars[idx + 3] = SanitizeRdsChar(b3);
                            if (b3 == 0x0D) Array.Fill(_rtChars, ' ', idx + 3, 64 - (idx + 3));
                        }
                    }
                }
                else if (dOk)
                {
                    int idx = seg * 2;
                    if (idx + 1 < 32)
                    {
                        byte b0 = (byte)(d >> 8), b1 = (byte)(d & 0xFF);
                        _rtChars[idx] = SanitizeRdsChar(b0);
                        if (b0 == 0x0D) Array.Fill(_rtChars, ' ', idx, 64 - idx);
                        else
                        {
                            _rtChars[idx + 1] = SanitizeRdsChar(b1);
                            if (b1 == 0x0D) Array.Fill(_rtChars, ' ', idx + 1, 64 - (idx + 1));
                        }
                    }
                }
            }
            else if (groupType == 4 && !versionB && cOk && dOk)
            {
                int hour = ((c & 0x01) << 4) | ((d >> 12) & 0x0F);
                int min = (d >> 6) & 0x3F;
                if (hour <= 23 && min <= 59)
                    _clockTimeUtc = $"{hour:D2}:{min:D2} UTC";
            }
        }
    }

    private void AddAfCode(int code)
    {
        if (code is >= 1 and <= 204)
        {
            double mhz = Math.Round(87.5 + code * 0.1, 1);
            if (_afMhz.Count < 25) _afMhz.Add(mhz);
        }
    }

    private static char SanitizeRdsChar(byte b)
    {
        if (b == 0x0D) return ' ';
        if (b is >= 0x20 and <= 0x7E) return (char)b;
        return b switch
        {
            0x81 => 'á', 0x82 => 'é', 0x83 => 'í', 0x84 => 'ó', 0x85 => 'ú',
            0x91 => 'Á', 0x92 => 'É', 0x93 => 'Í', 0x94 => 'Ó', 0x95 => 'Ú',
            0x9A => 'ñ', 0x8A => 'Ñ', 0x9B => 'ç', 0x8B => 'Ç',
            _ => ' '
        };
    }

    private static bool CheckOrCorrectBlock(ref uint block26, ushort syndrome, int expectedBlock)
    {
        ushort expectedOffset = OffsetSyndrome[expectedBlock];
        if (syndrome == expectedOffset) return true;
        if (expectedBlock == 2 && syndrome == OffsetSyndrome[4]) return true;

        // Single-bit FEC: XOR syndrome with expected offset and check if it matches a 1-bit flip
        ushort errSyn = (ushort)(syndrome ^ expectedOffset);
        if (SingleBitErrorPos.TryGetValue(errSyn, out int flipBit))
        {
            block26 ^= (1u << flipBit);
            return true;
        }
        if (expectedBlock == 2)
        {
            ushort errSynCp = (ushort)(syndrome ^ OffsetSyndrome[4]);
            if (SingleBitErrorPos.TryGetValue(errSynCp, out int flipBitCp))
            {
                block26 ^= (1u << flipBitCp);
                return true;
            }
        }
        return false;
    }

    private static ushort ComputeSyndrome(uint bits26)
    {
        uint reg = 0;
        for (int i = 25; i >= 0; i--)
        {
            uint msb = (reg >> 9) & 1u;
            reg = ((reg << 1) | ((bits26 >> i) & 1u)) & 0x3FFu;
            if (msb != 0) reg ^= (Poly & 0x3FFu);
        }
        return (ushort)reg;
    }

    private static double[] DesignLowPass(int taps, double normalizedCutoff)
    {
        double[] h = new double[taps];
        int mid = (taps - 1) / 2;
        double sum = 0;
        for (int i = 0; i < taps; i++)
        {
            int n = i - mid;
            double sinc = n == 0 ? 2.0 * normalizedCutoff : Math.Sin(2.0 * Math.PI * normalizedCutoff * n) / (Math.PI * n);
            double w = 0.54 - 0.46 * Math.Cos(2.0 * Math.PI * i / (taps - 1));
            h[i] = sinc * w;
            sum += h[i];
        }
        for (int i = 0; i < taps; i++) h[i] /= sum;
        return h;
    }

    public RdsSnapshot GetSnapshot()
    {
        lock (_stateLock)
        {
            string ps = new string(_psChars).Trim();
            string rt = new string(_rtChars).Trim();
            double q = _recentTotal > 0 ? Math.Round(100.0 * _recentGood / _recentTotal, 0) : 0;
            return new RdsSnapshot
            {
                Synced = _synced && _goodGroups > 0,
                PiHex = _pi != 0 ? _pi.ToString("X4") : "",
                PsName = ps,
                RadioText = rt,
                Pty = (_pty >= 0 && _pty < PtyEuNames.Length && _goodGroups > 0) ? PtyEuNames[_pty] : "",
                TrafficProgram = _tp,
                TrafficAnnouncement = _ta,
                IsMusic = _ms,
                StereoFlag = _stereoFlag,
                ClockTimeUtc = _clockTimeUtc,
                AlternativeFreqsMhz = _afMhz.ToList(),
                GoodGroups = _goodGroups,
                BadBlocks = _badBlocks,
                QualityPct = q
            };
        }
    }
}
