using System;
using System.Collections.Generic;

namespace Simulator;

/// <summary>A fish from the game's Data/Fish.</summary>
public sealed record FishInfo(string Id, string Name, float Difficulty, int Motion);

/// <summary>The player's rod and level for one simulated catch.</summary>
public sealed record Setup(string Label, int FishingLevel, bool TrainingRod = false, int CorkBobbers = 0, int BarbedHooks = 0, int LeadBobbers = 0, bool TreasureHunter = false, bool Treasure = false)
{
    public List<string> Bobbers()
    {
        var list = new List<string>();
        for (int i = 0; i < CorkBobbers; i++) list.Add("(O)695");
        for (int i = 0; i < BarbedHooks; i++) list.Add("(O)691");
        for (int i = 0; i < LeadBobbers; i++) list.Add("(O)692");
        if (TreasureHunter) list.Add("(O)693");
        return list;
    }
}

/// <summary>
/// A copy of Stardew Valley 1.6.15's <c>StardewValley.Menus.BobberBar</c> minigame logic (constructor and
/// <c>update</c>), ported line by line from the decompiled game with sound, drawing and UI removed.
/// Kept separate from the controller's own physics model on purpose, so the simulator checks the
/// controller against the game's rules rather than against itself.
/// </summary>
public sealed class GameMinigame
{
    private const int FrameMs = 16; // GameTime.ElapsedGameTime.Milliseconds at 60 FPS

    private readonly Random random;

    /// <summary>
    /// The fish's movement draws come from their own stream so the fish's path doesn't depend on what the
    /// player does (in the game both share Game1.random, which every other system also draws from, so the
    /// split changes nothing about the odds). This lets the oracle know the fish's whole path in advance.
    /// </summary>
    private readonly Random fishRandom;
    private readonly List<string> bobbers;
    private readonly bool beginnersRod;
    private float scale;
    private bool fadeIn = true;
    public bool fishShakeNonZero;

    public float difficulty;
    public int motionType;
    public float bobberPosition = 548f;
    public float bobberSpeed;
    public float bobberAcceleration;
    public float bobberTargetPosition;
    public float floaterSinkerAcceleration;
    public float treasurePosition;
    public float treasureCatchLevel;
    public float treasureAppearTimer;
    public float treasureScale;
    public bool bobberInBar;
    public bool buttonPressed;
    public bool treasure;
    public bool treasureCaught;
    public bool perfect;
    public int bobberBarHeight;
    public float bobberBarPos;
    public float bobberBarSpeed;
    public float distanceFromCatching = 0.3f;

    /// <summary>Keep running after a catch or escape (used to record a fish's path).</summary>
    public bool Endless { get; init; }

    public bool Done { get; private set; }
    public bool Caught { get; private set; }
    public int Frames { get; private set; }

    public GameMinigame(FishInfo fish, Setup setup, Random random)
    {
        this.random = random;
        fishRandom = new Random(random.Next());
        bobbers = setup.Bobbers();
        treasure = setup.Treasure;
        treasureAppearTimer = random.Next(1000, 3000);
        beginnersRod = setup.TrainingRod;
        bobberBarHeight = 96 + setup.FishingLevel * 8;
        if (setup.FishingLevel < 5 && beginnersRod)
            bobberBarHeight += 40 - setup.FishingLevel * 8;
        difficulty = fish.Difficulty;
        motionType = fish.Motion;
        perfect = true;
        bobberBarHeight += Count("(O)695") * 24;
        bobberBarPos = 568 - bobberBarHeight;
        bobberPosition = 508f;
        bobberTargetPosition = (100f - difficulty) / 100f * 548f;
    }

    private int Count(string id)
    {
        int n = 0;
        foreach (string b in bobbers)
            if (b == id) n++;
        return n;
    }

    private static int SafeNext(Random random, int minValue, int maxValue) => minValue >= maxValue ? maxValue : random.Next(minValue, maxValue);

    /// <summary>Run one game tick. <paramref name="readButton"/> is called where the game reads the reel button.</summary>
    public void Update(Func<GameMinigame, bool> readButton)
    {
        if (Done)
            return;
        Frames++;

        if (fadeIn)
        {
            scale += 0.05f;
            if (scale >= 1f)
            {
                scale = 1f;
                fadeIn = false;
            }
            return;
        }

        if (fishRandom.NextDouble() < (double)(difficulty * (float)((motionType != 2) ? 1 : 20) / 4000f) && (motionType != 2 || bobberTargetPosition == -1f))
        {
            float num = 548f - bobberPosition;
            float num2 = bobberPosition;
            float num3 = Math.Min(99f, difficulty + (float)fishRandom.Next(10, 45)) / 100f;
            bobberTargetPosition = bobberPosition + (float)fishRandom.Next((int)Math.Min(0f - num2, num), (int)num) * num3;
        }
        switch (motionType)
        {
            case 4:
                floaterSinkerAcceleration = Math.Max(floaterSinkerAcceleration - 0.01f, -1.5f);
                break;
            case 3:
                floaterSinkerAcceleration = Math.Min(floaterSinkerAcceleration + 0.01f, 1.5f);
                break;
        }
        if (Math.Abs(bobberPosition - bobberTargetPosition) > 3f && bobberTargetPosition != -1f)
        {
            bobberAcceleration = (bobberTargetPosition - bobberPosition) / ((float)fishRandom.Next(10, 30) + (100f - Math.Min(100f, difficulty)));
            bobberSpeed += (bobberAcceleration - bobberSpeed) / 5f;
        }
        else if (motionType != 2 && fishRandom.NextDouble() < (double)(difficulty / 2000f))
        {
            bobberTargetPosition = bobberPosition + (float)((fishRandom.Next(2) == 0) ? fishRandom.Next(-100, -51) : fishRandom.Next(50, 101));
        }
        else
        {
            bobberTargetPosition = -1f;
        }
        if (motionType == 1 && fishRandom.NextDouble() < (double)(difficulty / 1000f))
        {
            bobberTargetPosition = bobberPosition + (float)((fishRandom.Next(2) == 0) ? SafeNext(fishRandom, -100 - (int)difficulty * 2, -51) : SafeNext(fishRandom, 50, 101 + (int)difficulty * 2));
        }
        bobberTargetPosition = Math.Max(-1f, Math.Min(bobberTargetPosition, 548f));
        bobberPosition += bobberSpeed + floaterSinkerAcceleration;
        if (bobberPosition > 532f)
            bobberPosition = 532f;
        else if (bobberPosition < 0f)
            bobberPosition = 0f;

        bobberInBar = bobberPosition + 12f <= bobberBarPos - 32f + (float)bobberBarHeight && bobberPosition - 16f >= bobberBarPos - 32f;
        if (bobberPosition >= (float)(548 - bobberBarHeight) && bobberBarPos >= (float)(568 - bobberBarHeight - 4))
            bobberInBar = true;

        buttonPressed = readButton(this);

        float num5 = buttonPressed ? (-0.25f) : 0.25f;
        if (buttonPressed && num5 < 0f && (bobberBarPos == 0f || bobberBarPos == (float)(568 - bobberBarHeight)))
            bobberBarSpeed = 0f;
        if (bobberInBar)
        {
            num5 *= bobbers.Contains("(O)691") ? 0.3f : 0.6f;
            if (bobbers.Contains("(O)691"))
            {
                for (int i = 0; i < Count("(O)691"); i++)
                {
                    if (bobberPosition + 16f < bobberBarPos + (float)(bobberBarHeight / 2))
                        bobberBarSpeed -= (i > 0) ? 0.05f : 0.2f;
                    else
                        bobberBarSpeed += (i > 0) ? 0.05f : 0.2f;
                    if (i > 0)
                        num5 *= 0.9f;
                }
            }
        }
        bobberBarSpeed += num5;
        bobberBarPos += bobberBarSpeed;
        if (bobberBarPos + (float)bobberBarHeight > 568f)
        {
            bobberBarPos = 568 - bobberBarHeight;
            bobberBarSpeed = (0f - bobberBarSpeed) * 2f / 3f * (bobbers.Contains("(O)692") ? ((float)Count("(O)692") * 0.1f) : 1f);
        }
        else if (bobberBarPos < 0f)
        {
            bobberBarPos = 0f;
            bobberBarSpeed = (0f - bobberBarSpeed) * 2f / 3f;
        }

        bool flag = false;
        if (treasure)
        {
            float num7 = treasureAppearTimer;
            treasureAppearTimer -= FrameMs;
            if (treasureAppearTimer <= 0f)
            {
                if (treasureScale < 1f && !treasureCaught)
                {
                    if (num7 > 0f)
                    {
                        if (bobberBarPos > 274f)
                        {
                            treasurePosition = random.Next(8, (int)bobberBarPos - 20);
                        }
                        else
                        {
                            int num8 = Math.Min(528, (int)bobberBarPos + bobberBarHeight);
                            int num9 = 500;
                            treasurePosition = (num8 > num9) ? (num9 - 1) : random.Next(num8, num9);
                        }
                    }
                    treasureScale = Math.Min(1f, treasureScale + 0.1f);
                }
                flag = treasurePosition + 12f <= bobberBarPos - 32f + (float)bobberBarHeight && treasurePosition - 16f >= bobberBarPos - 32f;
                if (flag && !treasureCaught)
                {
                    treasureCatchLevel += 0.0135f;
                    if (treasureCatchLevel >= 1f)
                        treasureCaught = true;
                }
                else if (treasureCaught)
                {
                    treasureScale = Math.Max(0f, treasureScale - 0.1f);
                }
                else
                {
                    treasureCatchLevel = Math.Max(0f, treasureCatchLevel - 0.01f);
                }
            }
        }

        if (bobberInBar)
        {
            distanceFromCatching += 0.002f;
            // fishShake = (Next(-10, 11) / 10, Next(-10, 11) / 10); it is zero 1 time in 441.
            fishShakeNonZero = random.Next(-10, 11) != 0 | random.Next(-10, 11) != 0;
        }
        else if (!flag || treasureCaught || !bobbers.Contains("(O)693"))
        {
            if (fishShakeNonZero)
                perfect = false;
            // Assumes the player has caught a fish before (first-ever catches are easier).
            distanceFromCatching -= beginnersRod ? 0.002f : 0.003f;
            fishShakeNonZero = false;
        }
        distanceFromCatching = Math.Max(0f, Math.Min(1f, distanceFromCatching));

        if (Endless)
            return;
        if (distanceFromCatching <= 0f)
        {
            Done = true;
            Caught = false;
        }
        else if (distanceFromCatching >= 1f)
        {
            Done = true;
            Caught = true;
        }
    }
}
