using UnityEngine;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

public class HighscoreManager : MonoBehaviour
{
    public static HighscoreManager instance;

    private string highscorePath;
    private HighscoreList highscores;
    private const int MAX_HIGHSCORES = 3;

    // Change this to your own secret string. The AES key is derived from it.
    private const string ENCRYPTION_SECRET = "CHANGE_ME_to_something_unique_for_your_game";

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
            return;
        }

        //highscorePath = Application.persistentDataPath + "/highscores.json";
#if UNITY_EDITOR
        // Editor only: saves inside Assets/Scripts so it's easy to find and delete
        highscorePath = Path.Combine(Application.dataPath, "Scripts", "highscores.json");
#else
    // Builds: the proper writable location for save data
    highscorePath = Path.Combine(Application.persistentDataPath, "highscores.json");
#endif
        LoadHighscores();
    }

    #region Encryption

    /// <summary>
    /// Derives a 256-bit AES key from the secret string
    /// </summary>
    private static byte[] GetKey()
    {
        using (SHA256 sha = SHA256.Create())
        {
            return sha.ComputeHash(Encoding.UTF8.GetBytes(ENCRYPTION_SECRET));
        }
    }

    /// <summary>
    /// Encrypts text with AES. A random IV is generated each time and
    /// prepended to the ciphertext. Returns the result as a Base64 string.
    /// </summary>
    private static string Encrypt(string plainText)
    {
        using (Aes aes = Aes.Create())
        {
            aes.Key = GetKey();
            aes.GenerateIV();

            byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);

            using (ICryptoTransform encryptor = aes.CreateEncryptor())
            {
                byte[] cipherBytes = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);

                // Layout: [IV (16 bytes)][ciphertext]
                byte[] result = new byte[aes.IV.Length + cipherBytes.Length];
                System.Buffer.BlockCopy(aes.IV, 0, result, 0, aes.IV.Length);
                System.Buffer.BlockCopy(cipherBytes, 0, result, aes.IV.Length, cipherBytes.Length);

                return System.Convert.ToBase64String(result);
            }
        }
    }

    /// <summary>
    /// Decrypts a Base64 string produced by Encrypt(). Throws if the data is invalid or tampered with.
    /// </summary>
    private static string Decrypt(string encryptedText)
    {
        byte[] fullData = System.Convert.FromBase64String(encryptedText);

        using (Aes aes = Aes.Create())
        {
            aes.Key = GetKey();

            int ivLength = aes.BlockSize / 8; // 16 bytes
            if (fullData.Length <= ivLength)
            {
                throw new CryptographicException("Encrypted data is too short.");
            }

            byte[] iv = new byte[ivLength];
            byte[] cipherBytes = new byte[fullData.Length - ivLength];
            System.Buffer.BlockCopy(fullData, 0, iv, 0, ivLength);
            System.Buffer.BlockCopy(fullData, ivLength, cipherBytes, 0, cipherBytes.Length);

            aes.IV = iv;

            using (ICryptoTransform decryptor = aes.CreateDecryptor())
            {
                byte[] plainBytes = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);
                return Encoding.UTF8.GetString(plainBytes);
            }
        }
    }

    #endregion

    /// <summary>
    /// Loads and decrypts highscores from file
    /// </summary>
    void LoadHighscores()
    {
        if (File.Exists(highscorePath))
        {
            try
            {
                string encrypted = File.ReadAllText(highscorePath);
                string json = Decrypt(encrypted);
                highscores = JsonUtility.FromJson<HighscoreList>(json);

                if (highscores == null || highscores.entries == null)
                {
                    highscores = new HighscoreList();
                }
                // Fix any previously saved out-of-order entries
                var sorted = highscores.entries
                    .OrderBy(e => TimeStringToSeconds(e.time))
                    .ToList();

                bool changed = false;
                for (int i = 0; i < sorted.Count; i++)
                {
                    if (!ReferenceEquals(sorted[i], highscores.entries[i]) || sorted[i].place != i + 1)
                    {
                        changed = true;
                    }
                    sorted[i].place = i + 1;
                }

                highscores.entries = sorted;

                // Write the corrected order back to disk
                if (changed)
                {
                    SaveHighscores();
                }
            }
            catch
            {
                Debug.LogWarning("Failed to load highscores (corrupted or modified file). Creating new list.");
                highscores = new HighscoreList();
            }
        }
        else
        {
            highscores = new HighscoreList();
        }
    }

    /// <summary>
    /// Encrypts and saves highscores to file
    /// </summary>
    void SaveHighscores()
    {
        string json = JsonUtility.ToJson(highscores);
        string encrypted = Encrypt(json);
        File.WriteAllText(highscorePath, encrypted);
        Debug.Log($"Highscores saved to: {highscorePath}");
    }

    /// <summary>
    /// Checks if a time qualifies for the highscore list
    /// Returns position (1, 2, 3) if it qualifies, or -1 if it doesn't
    /// </summary>
    public int CheckHighscorePosition(string timeString)
    {
        float newTime = TimeStringToSeconds(timeString);

        // Find the first entry this time beats
        for (int i = 0; i < highscores.entries.Count; i++)
        {
            if (newTime < TimeStringToSeconds(highscores.entries[i].time))
            {
                return i + 1;
            }
        }

        // Not faster than anyone: only qualifies if there's still room
        if (highscores.entries.Count < MAX_HIGHSCORES)
        {
            return highscores.entries.Count + 1;
        }

        return -1; // Doesn't qualify
    }

    /// <summary>
    /// Adds a new highscore entry
    /// </summary>
    public void AddHighscore(string playerName, string timeString)
    {
        int position = CheckHighscorePosition(timeString);

        if (position == -1)
        {
            Debug.LogWarning("Time doesn't qualify for highscores!");
            return;
        }

        // Create new entry
        HighscoreEntry newEntry = new HighscoreEntry(playerName, timeString, position);

        // Insert at correct position (1-indexed to 0-indexed)
        highscores.entries.Insert(position - 1, newEntry);

        // Remove the worst entry if we exceed max
        if (highscores.entries.Count > MAX_HIGHSCORES)
        {
            highscores.entries.RemoveAt(MAX_HIGHSCORES);
        }

        // Update all positions
        for (int i = 0; i < highscores.entries.Count; i++)
        {
            highscores.entries[i].place = i + 1;
        }

        SaveHighscores();
        Debug.Log($"Added highscore: {playerName} - {timeString} at position {position}");
    }

    /// <summary>
    /// Gets all highscore entries (sorted by position)
    /// </summary>
    public List<HighscoreEntry> GetHighscores()
    {
        return highscores.entries;
    }

    /// <summary>
    /// Gets highscore entries as formatted strings for UI display
    /// </summary>
    public List<string> GetFormattedHighscores()
    {
        List<string> formatted = new List<string>();

        if (highscores == null || highscores.entries == null)
        {
            return formatted;
        }

        foreach (var entry in highscores.entries)
        {
            formatted.Add($"{entry.place}. {entry.playerName} - {entry.time}");
        }

        return formatted;
    }

    /// <summary>
    /// Converts time string (MM:SS format) to total seconds
    /// </summary>
    private float TimeStringToSeconds(string timeStr)
    {
        string[] parts = timeStr.Split(':');
        if (parts.Length == 2 && float.TryParse(parts[0], out float minutes) && float.TryParse(parts[1], out float seconds))
        {
            return (minutes * 60) + seconds;
        }
        return float.MaxValue; // If parsing fails, treat as worst time
    }

    /// <summary>
    /// Clears all highscores (useful for testing)
    /// </summary>
    public void ClearHighscores()
    {
        highscores.entries.Clear();
        SaveHighscores();
        Debug.Log("Highscores cleared!");
    }
}