using System;
using System.Collections.Generic;

namespace ArcMapAI
{
    internal static class QuickCommandSorter
    {
        public static List<QuickCommand> Sort(IEnumerable<QuickCommand> commands,
            bool initialSort, Func<string, int> useCount, Func<string, long> lastUsed)
        {
            List<QuickCommand> list = new List<QuickCommand>();
            if (commands != null)
            {
                foreach (QuickCommand command in commands)
                    list.Add(command);
            }
            Dictionary<string, int> originalOrder = new Dictionary<string, int>();
            for (int index = 0; index < list.Count; index++)
                originalOrder[list[index].Id] = index;

            if (initialSort)
            {
                list.Sort(delegate(QuickCommand left, QuickCommand right)
                {
                    int comparison = String.Compare(left.SortInitial, right.SortInitial, StringComparison.OrdinalIgnoreCase);
                    if (comparison != 0)
                        return comparison;
                    comparison = String.Compare(left.Title, right.Title, StringComparison.CurrentCulture);
                    if (comparison != 0)
                        return comparison;
                    return originalOrder[left.Id].CompareTo(originalOrder[right.Id]);
                });
            }
            else
            {
                list.Sort(delegate(QuickCommand left, QuickCommand right)
                {
                    int comparison = useCount(right.Id).CompareTo(useCount(left.Id));
                    if (comparison != 0)
                        return comparison;
                    comparison = lastUsed(right.Id).CompareTo(lastUsed(left.Id));
                    if (comparison != 0)
                        return comparison;
                    return originalOrder[left.Id].CompareTo(originalOrder[right.Id]);
                });
            }
            return list;
        }
    }
}
