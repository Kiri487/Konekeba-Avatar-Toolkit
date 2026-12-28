namespace Studio
{
    // Slots 1..51 match MediaPipe. Slot 0 is auxiliary input, never an output channel.
    public enum FaceChannel
    {
        CheekWidth, BrowDownLeft, BrowDownRight, BrowInnerUp, BrowOuterUpLeft, BrowOuterUpRight,
        CheekPuff, CheekSquintLeft, CheekSquintRight, EyeBlinkLeft, EyeBlinkRight,
        EyeLookDownLeft, EyeLookDownRight, EyeLookInLeft, EyeLookInRight, EyeLookOutLeft,
        EyeLookOutRight, EyeLookUpLeft, EyeLookUpRight, EyeSquintLeft, EyeSquintRight,
        EyeWideLeft, EyeWideRight, JawForward, JawLeft, JawOpen, JawRight, MouthClose,
        MouthDimpleLeft, MouthDimpleRight, MouthFrownLeft, MouthFrownRight, MouthFunnel,
        MouthLeft, MouthLowerDownLeft, MouthLowerDownRight, MouthPressLeft, MouthPressRight,
        MouthPucker, MouthRight, MouthRollLower, MouthRollUpper, MouthShrugLower,
        MouthShrugUpper, MouthSmileLeft, MouthSmileRight, MouthStretchLeft, MouthStretchRight,
        MouthUpperUpLeft, MouthUpperUpRight, NoseSneerLeft, NoseSneerRight,
        MouthTiltLeft, MouthTiltRight, CheekPuffLeft, CheekPuffRight,
        Pitch, Yaw, Roll, Count
    }
}
