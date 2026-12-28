using System;
using UnityEngine;

namespace Studio.Validation
{
    // Nothing was chosen yet, which is no failure.
    public sealed class NoModelException : Exception
    {
        public NoModelException() : base("No model chosen") { }
    }

    public interface IAvatarBinding : IDisposable
    {
        GameObject Root { get; }
        Animator Animator { get; }
        ExpressionBinding Eyes { get; }
        string Notice { get; }
        string Identity { get; }
    }

    public sealed class AvatarBinding : IAvatarBinding
    {
        readonly Action release;
        bool disposed;
        // Faces that came with the file.
        public System.Collections.Generic.IReadOnlyList<Expression> Presets { get; }
        public HairMotion Hair { get; private set; }
        public GameObject Root { get; }
        public Animator Animator { get; }
        public ExpressionBinding Eyes { get; }
        public string Notice { get; }
        public string Identity { get; }

        public AvatarBinding(GameObject root, Animator animator, ExpressionBinding eyes, Action release,
            string notice = "", string identity = null, HairMotion hair = null,
            System.Collections.Generic.IReadOnlyList<Expression> presets = null)
        {
            Root = root;
            Animator = animator;
            Eyes = eyes;
            this.release = release;
            Notice = notice;
            Identity = identity;
            Hair = hair;
            Presets = presets;
        }

        // Clothes bring their own chains.
        internal void AddHair(HairMotion more)
        {
            if (Hair == null) Hair = more;
            else if (more != null) Hair.Take(more);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Hair?.Reset();
            if (Root) Root.SetActive(false);
            release();
        }
    }
}
