using System.Collections;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using StarCitizenMobiGlass.Telemetry.Generated;

namespace StarCitizenMobiGlass.TelemetrySimulator;

/// <summary>A wire-coverage fixture. Values are synthetic and do not represent measurements from the game.</summary>
internal static class SchemaCoverage
{
    public static TelemetryStreamResponse Create()
    {
        var frame = new TelemetryStreamResponse();
        Populate(frame);
        frame.Actor.State.Locomotion = ActorLocomotionState.Seated;
        frame.Actor.State.CrewRole = ActorCrewRole.Pilot;
        frame.Actor.Vitals.HeartRate = 92;
        frame.Actor.Vitals.Pressure = 0.75f;
        frame.Actor.Vitals.Gravity = 0.4f;
        frame.Actor.Vitals.IntoxicationLevel = 2;
        frame.Actor.Environment.ExternalTemperature = -18;
        frame.Actor.Environment.AmbientRadiationRate = 0.25f;
        frame.Vehicle.State.Type = VehicleType.Spaceship;
        frame.Vehicle.State.Shields.Faces.Clear();
        frame.Vehicle.State.Shields.Faces.AddRange([0.25f, 0.5f, 0.75f, 1f]);
        frame.Vehicle.State.MasterMode.Mode = VehicleMasterMode.Scm;
        return frame;
    }

    private static void Populate(IMessage message)
    {
        foreach (var field in message.Descriptor.Fields.InFieldNumberOrder())
        {
            var value = Sample(field);
            if (field.IsRepeated)
                ((IList)field.Accessor.GetValue(message)).Add(value);
            else
                field.Accessor.SetValue(message, value);
        }
    }

    private static object Sample(FieldDescriptor field) => field.FieldType switch
    {
        FieldType.Message => NewMessage(field.MessageType),
        FieldType.Enum => Enum.ToObject(field.EnumType.ClrType, field.EnumType.Values.First(value => value.Number != 0).Number),
        FieldType.String => $"Synthetic {field.Name}",
        FieldType.Bool => true,
        FieldType.Float => 0.75f,
        FieldType.Double => 0.75,
        FieldType.Int32 => 2,
        FieldType.UInt32 => 2u,
        FieldType.Int64 => 25_000L,
        FieldType.UInt64 => 25_000UL,
        _ => throw new NotSupportedException($"Add a fixture for {field.FullName} ({field.FieldType})."),
    };

    private static IMessage NewMessage(MessageDescriptor descriptor)
    {
        var message = (IMessage)Activator.CreateInstance(descriptor.ClrType)!;
        Populate(message);
        return message;
    }
}
