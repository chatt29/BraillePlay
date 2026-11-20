using System.Collections.Generic;
using System.Threading.Tasks;
using Firebase.Firestore;

/// <summary>
/// Adds resume + status to quizzes you ALREADY have. It only writes these new fields
/// and never touches attempts, scores, unlocked or anything your current code writes:
///
///   status ("in_progress" | "completed"), currentQuestion, totalQuestions,
///   correctCount, answers, updatedAt   (+ title/teacherId for custom lessons)
///
///   Built-in lesson quiz -> Students/{id}/Progress/current
///                             lessons.lessonN.quizzes.quizM      (+ root "latest")
///   Custom lesson (made in the teacher app)
///                        -> Students/{id}/Progress/customed
///                             lessons.{lessonId}                 (+ root "latestLessonId")
/// </summary>
public class QuizRef
{
    public DocumentReference Doc;
    public string[] Path;
    public Dictionary<string, object> RootMarker;

    // built-in lesson quiz, e.g. Lesson(db, id, "lesson5", "quiz1")
    public static QuizRef Lesson(FirebaseFirestore db, string studentId, string lessonId, string quizId)
    {
        return new QuizRef
        {
            Doc = db.Collection("Students").Document(studentId).Collection("Progress").Document("current"),
            Path = new[] { "lessons", lessonId, "quizzes", quizId },
            RootMarker = new Dictionary<string, object> {
                { "latest", new Dictionary<string, object> { { "lessonId", lessonId }, { "quizId", quizId } } } }
        };
    }

    // custom lesson made in the teacher app (its quiz is part of the lesson)
    public static QuizRef CustomLesson(FirebaseFirestore db, string studentId, string lessonId)
    {
        return new QuizRef
        {
            Doc = db.Collection("Students").Document(studentId).Collection("Progress").Document("customed"),
            Path = new[] { "lessons", lessonId },
            RootMarker = new Dictionary<string, object> { { "latestLessonId", lessonId } }
        };
    }
}

public struct ResumeState
{
    public int NextIndex;      // 0-based question to show first
    public int CorrectCount;   // correct answers so far
    public bool Resumed;       // true if continuing an unfinished attempt
}

public static class QuizProgressService
{
    static string EntryPath(QuizRef r) => string.Join(".", r.Path);
    static string Dotted(QuizRef r, string field) => EntryPath(r) + "." + field;

    // nested form for SetAsync(MergeAll) - works when the document doesn't exist yet
    static Dictionary<string, object> Nested(QuizRef r, Dictionary<string, object> leaf)
    {
        object node = leaf;
        for (int i = r.Path.Length - 1; i >= 0; i--)
            node = new Dictionary<string, object> { { r.Path[i], node } };
        var root = (Dictionary<string, object>)node;
        foreach (var kv in r.RootMarker) root[kv.Key] = kv.Value;
        root["updatedAt"] = FieldValue.ServerTimestamp;
        return root;
    }

    // dotted form for UpdateAsync - only these fields change; an empty map replaces the old one
    static Dictionary<string, object> Flat(QuizRef r, Dictionary<string, object> leaf)
    {
        var flat = new Dictionary<string, object>();
        foreach (var kv in leaf) flat[Dotted(r, kv.Key)] = kv.Value;
        foreach (var kv in r.RootMarker) flat[kv.Key] = kv.Value;
        flat["updatedAt"] = FieldValue.ServerTimestamp;
        return flat;
    }

    /// <summary>
    /// Call when the quiz opens. Returns where to continue (or 0 for a fresh start).
    /// For custom lessons pass extraFields { "title": lessonTitle, "teacherId": teacherIdOfLesson }
    /// (both are in the CustomLessons document) so the teacher app can list the entry
    /// even before the student finishes.
    /// </summary>
    public static async Task<ResumeState> StartOrResume(
        QuizRef r, int totalQuestions, Dictionary<string, object> extraFields = null)
    {
        DocumentSnapshot snap = await r.Doc.GetSnapshotAsync();

        // continue an unfinished attempt of the same quiz
        if (snap.Exists
            && snap.TryGetValue(Dotted(r, "status"), out string status) && status == "in_progress"
            && snap.TryGetValue(Dotted(r, "currentQuestion"), out long idx)
            && snap.TryGetValue(Dotted(r, "totalQuestions"), out long saved)
            && saved == totalQuestions && idx < totalQuestions)
        {
            long correct = 0;
            snap.TryGetValue(Dotted(r, "correctCount"), out correct);
            var touch = new Dictionary<string, object>();
            if (extraFields != null) foreach (var kv in extraFields) touch[kv.Key] = kv.Value;
            await r.Doc.UpdateAsync(Flat(r, touch));   // refresh "latest" + updatedAt
            return new ResumeState { NextIndex = (int)idx, CorrectCount = (int)correct, Resumed = true };
        }

        // fresh attempt
        var leaf = new Dictionary<string, object>
        {
            { "status", "in_progress" },
            { "currentQuestion", 0 },
            { "totalQuestions", totalQuestions },
            { "correctCount", 0 },
            { "answers", new Dictionary<string, object>() }
        };
        if (extraFields != null) foreach (var kv in extraFields) leaf[kv.Key] = kv.Value;

        if (snap.Exists) await r.Doc.UpdateAsync(Flat(r, leaf));
        else await r.Doc.SetAsync(Nested(r, leaf), SetOptions.MergeAll);

        return new ResumeState { NextIndex = 0, CorrectCount = 0, Resumed = false };
    }

    /// <summary>Call after every answer. nextIndex = the 0-based question to show next.</summary>
    public static Task SaveAnswer(QuizRef r, string questionId, object answer,
                                  bool correct, int nextIndex, int correctCount)
    {
        var leaf = new Dictionary<string, object>
        {
            { "answers", new Dictionary<string, object> {
                { questionId, new Dictionary<string, object> {
                    { "answer", answer }, { "correct", correct } } } } },
            { "currentQuestion", nextIndex },
            { "correctCount", correctCount },
            { "status", "in_progress" }
        };
        return r.Doc.SetAsync(Nested(r, leaf), SetOptions.MergeAll);
    }

    /// <summary>Call after the last question - AFTER your existing code has saved the score.</summary>
    public static Task FinishQuiz(QuizRef r, int correctCount, int totalQuestions)
    {
        var leaf = new Dictionary<string, object>
        {
            { "status", "completed" },
            { "currentQuestion", totalQuestions },
            { "correctCount", correctCount }
        };
        return r.Doc.SetAsync(Nested(r, leaf), SetOptions.MergeAll);
    }

    /// <summary>"not_started" / "in_progress" / "completed" - for Start / Continue / Retake buttons.
    /// Entries from before this feature have no status, so it's worked out from the old fields.</summary>
    public static async Task<string> GetStatus(QuizRef r)
    {
        DocumentSnapshot snap = await r.Doc.GetSnapshotAsync();
        if (!snap.Exists) return "not_started";
        if (snap.TryGetValue(Dotted(r, "status"), out string status)) return status;
        long attempts = 0;
        snap.TryGetValue(Dotted(r, "attempts"), out attempts);
        if (snap.TryGetValue(Dotted(r, "completed"), out bool completed))
            return completed ? "completed" : (attempts > 0 ? "in_progress" : "not_started");
        return attempts > 0 ? "completed" : "not_started";   // custom-lesson entries have no 'completed' flag
    }
}