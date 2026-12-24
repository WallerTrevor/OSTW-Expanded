#nullable enable

using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Workshop;

namespace Deltin.Deltinteger.Parse
{
    public class SubroutineCollection(MetaElementSettings settings)
    {
        private List<Subroutine> Subroutines { get; } = new List<Subroutine>();
        private int CurrentID = 0;
        // Whether the code gave a subroutine its place (a vanilla subroutine's): dead code then leaves the places as they are.
        private bool placed;

        /// <summary>How many subroutines there are.</summary>
        public int Count => Subroutines.Count;

        public Subroutine NewSubroutine(string name, int? id = null)
        {
            // Get the next available name.
            name = CompileIndexedElements.WorkshopNameFromCodeName(name, Subroutines.Select(sr => sr.Name).ToArray(), settings);

            if (id is not null)
                placed = true;
            if (id is null)
            {
                while (Subroutines.Any(subroutine => subroutine.ID == CurrentID))
                {
                    CurrentID++;
                }

                id = CurrentID;
                CurrentID++;
            }

            Subroutine newRoutine = new Subroutine(id.Value, name);
            Subroutines.Add(newRoutine);

            return newRoutine;
        }

        /// <summary>Takes out the subroutines dead code leaves uncalled (DeadCode.cs). The others close up, unless the code
        /// gave one its place.</summary>
        public void KeepOnly(System.Func<Subroutine, bool> keep)
        {
            Subroutines.RemoveAll(subroutine => !keep(subroutine));
            if (!placed)
                for (int i = 0; i < Subroutines.Count; i++)
                    Subroutines[i].ID = i;
        }

        public void ToWorkshop(WorkshopBuilder builder)
        {
            if (Subroutines.Count == 0) return;

            builder.AppendKeywordLine("subroutines");
            builder.AppendLine("{");
            builder.Indent();

            foreach (Subroutine routine in Subroutines)
                builder.AppendLine(routine.ID.ToString() + ": " + routine.Name);

            builder.Outdent();
            builder.AppendLine("}");
            builder.AppendLine();
        }
    }
}