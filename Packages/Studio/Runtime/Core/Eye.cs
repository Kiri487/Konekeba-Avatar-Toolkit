namespace Studio
{
    public static class Eye
    {
        public static float Close(float neutral, float amount) => neutral + (1 - neutral) * amount;
    }
}
