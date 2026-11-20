using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Firebase.Firestore;
using UnityEngine;

/// <summary>
/// FALLBACK ONLY - use this if you cannot recover your original CustomProgressSaver.
/// It is rebuilt from the fields the teacher app reads, not from your original code,
/// so check it against what you had:
///   Students/{id}/Progress/customed  ->  lessons.{lessonId}
///     title, teacherId, bestScore, lastScore, attempts, lastPlayedAt
/// Scores are saved as a PERCENT (0-100), like the built-in lessons' highestScore.
/// If your original saved raw scores instead, change `percent` to `score`.
/// </summary>
public static class CustomProgressSaver
{
    public static async Task Save(string studentId, string lessonId, string title,
                                  string teacherId, int score, int total)
    {
        if (string.IsNullOrEmpty(studentId))
            throw new ArgumentException("No student id - is the student logged in?");

        DocumentReference doc = FirebaseFirestore.DefaultInstance
            .Collection("Students").Document(studentId)
            .Collection("Progress").Document("customed");

        DocumentSnapshot snap = await doc.GetSnapshotAsync();
        long attempts = 0, best = 0;
        if (snap.Exists)
        {
            snap.TryGetValue("lessons." + lessonId + ".attempts", out attempts);
            snap.TryGetValue("lessons." + lessonId + ".bestScore", out best);
        }

        long percent = Mathf.RoundToInt(100f * score / Mathf.Max(1, total));

        var entry = new Dictionary<string, object>
        {
            { "title", title },
            { "teacherId", teacherId },
            { "bestScore", Math.Max(best, percent) },
            { "lastScore", percent },
            { "attempts", attempts + 1 },
            { "lastPlayedAt", FieldValue.ServerTimestamp }
        };
        var root = new Dictionary<string, object> {
            { "lessons", new Dictionary<string, object> { { lessonId, entry } } } };

        await doc.SetAsync(root, SetOptions.MergeAll);
    }
}