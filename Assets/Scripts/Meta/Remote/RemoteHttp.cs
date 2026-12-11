// Domino Spark: injectable HTTP and background-work seams for the over-the-air
// service, so tests can run it synchronously against fakes.

using System;
using System.Collections;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace DominoSpark.Meta.Remote
{
    public sealed class HttpResult
    {
        /// <summary>HTTP status, or 0 when the request never got an answer.</summary>
        public long Status;
        public byte[] Body;
        public string ETag;
        /// <summary>Transport error (offline, timeout, DNS, TLS, too large). Null when a status was received.</summary>
        public string Error;

        public bool IsNetworkError => Error != null;
    }

    public interface IHttpClient
    {
        /// <summary>GETs a URL; `done` is always called exactly once.</summary>
        void Get(string url, string ifNoneMatch, int timeoutSeconds, long maxBytes, Action<HttpResult> done);
    }

    public interface IWorkRunner
    {
        /// <summary>Runs CPU work off the game loop when possible and reports back on the main thread.</summary>
        void Run<T>(Func<T> work, Action<T> done);
    }

    public sealed class InlineWorkRunner : IWorkRunner
    {
        public void Run<T>(Func<T> work, Action<T> done) => done(work());
    }

    /// <summary>UnityWebRequest client and thread-pool work runner driven by a MonoBehaviour's coroutines.</summary>
    public sealed class UnityRemoteBackend : IHttpClient, IWorkRunner
    {
        private readonly MonoBehaviour host;

        public UnityRemoteBackend(MonoBehaviour host) { this.host = host; }

        public void Get(string url, string ifNoneMatch, int timeoutSeconds, long maxBytes, Action<HttpResult> done)
        {
            host.StartCoroutine(GetRoutine(url, ifNoneMatch, timeoutSeconds, maxBytes, done));
        }

        private static IEnumerator GetRoutine(string url, string ifNoneMatch, int timeoutSeconds, long maxBytes, Action<HttpResult> done)
        {
            using (var req = UnityWebRequest.Get(url))
            {
                req.timeout = timeoutSeconds;
                if (!string.IsNullOrEmpty(ifNoneMatch)) req.SetRequestHeader("If-None-Match", ifNoneMatch);
                var op = req.SendWebRequest();
                while (!op.isDone)
                {
                    if (maxBytes > 0 && (long)req.downloadedBytes > maxBytes)
                    {
                        req.Abort();
                        done(new HttpResult { Error = "response larger than " + maxBytes + " bytes" });
                        yield break;
                    }
                    yield return null;
                }
                var result = new HttpResult { Status = req.responseCode, ETag = req.GetResponseHeader("ETag") };
                if (req.result == UnityWebRequest.Result.ConnectionError || req.result == UnityWebRequest.Result.DataProcessingError)
                    result.Error = req.error ?? "connection error";
                else
                    result.Body = req.downloadHandler != null ? req.downloadHandler.data : null;
                done(result);
            }
        }

        public void Run<T>(Func<T> work, Action<T> done)
        {
            host.StartCoroutine(RunRoutine(work, done));
        }

        private static IEnumerator RunRoutine<T>(Func<T> work, Action<T> done)
        {
            var task = Task.Run(work);
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) throw task.Exception.GetBaseException();
            done(task.Result);
        }
    }
}
