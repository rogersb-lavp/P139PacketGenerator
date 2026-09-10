using System;

public class MovementSimulator
{
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }
    public double SpeedMps { get; private set; }
    public double HeadingDegrees { get; private set; }

    public MovementSimulator(double lat, double lon, double speedMph, double headingDegrees)
    {
        Latitude = lat;
        Longitude = lon;
        SetSpeedMph(speedMph);
        HeadingDegrees = headingDegrees;
    }

    public void SetSpeedMph(double mph) => SpeedMps = mph * 0.44704;

    public void SetHeading(double heading) => HeadingDegrees = heading;

    public void Step(double seconds)
    {
        double distance = SpeedMps * seconds; // meters
        double dLat = distance / 111320.0;
        double rad = Latitude * Math.PI / 180.0;
        double dLon = distance / (111320.0 * Math.Cos(rad));

        // Simple heading: 0 = north, 90 = east, etc. For full realism, rotate vector; for now, basic north/east.
        // You can refine this later; this is a placeholder.
        Latitude += dLat;
        Longitude += dLon;
    }
}
