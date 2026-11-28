namespace BiliSaber.Core;

public static class DanmakuColor
{
    public static float Hue(long senderId, string senderName)
    {
        unchecked
        {
            uint hash = 2166136261;
            if (senderId > 0)
            {
                hash = (hash ^ (uint)senderId) * 16777619;
                hash = (hash ^ (uint)((ulong)senderId >> 32)) * 16777619;
            }
            else
            {
                foreach (char character in senderName)
                    hash = (hash ^ character) * 16777619;
            }

            // Spread nearby numeric IDs around the hue wheel.
            hash ^= hash >> 16;
            hash *= 0x7feb352d;
            hash ^= hash >> 15;
            return (hash & 0xffff) / 65536f;
        }
    }
}
