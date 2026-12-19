using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Caudalio.Core;

/// <summary>Consulta NBSTAT (NetBIOS) para obtener el nombre de un equipo de la red.</summary>
internal static class NetBios
{
    public static async Task<string?> QueryAsync(IPAddress address, CancellationToken ct)
    {
        try
        {
            using var client = new UdpClient(AddressFamily.InterNetwork);
            byte[] query = BuildQuery();

            await client.SendAsync(query, new IPEndPoint(address, 137), ct);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(900);

            UdpReceiveResult result = await client.ReceiveAsync(timeout.Token);
            return Parse(result.Buffer);
        }
        catch
        {
            return null;
        }
    }

    private static byte[] BuildQuery()
    {
        var packet = new byte[50];
        packet[0] = 0x42;
        packet[1] = 0x42;
        packet[5] = 0x01; // una pregunta
        packet[12] = 0x20; // longitud del nombre codificado
        packet[13] = 0x43; // '*'
        packet[14] = 0x4B;
        for (int i = 15; i < 45; i++)
            packet[i] = 0x41; // relleno
        packet[45] = 0x00;
        packet[46] = 0x00;
        packet[47] = 0x21; // NBSTAT
        packet[48] = 0x00;
        packet[49] = 0x01; // clase IN
        return packet;
    }

    internal static string? Parse(byte[] buffer)
    {
        if (buffer.Length < 63)
            return null;

        int answers = (buffer[6] << 8) | buffer[7];
        if (answers <= 0)
            return null;

        int offset = 50; // cabecera (12) + pregunta repetida (38)
        if (offset + 13 > buffer.Length)
            return null;

        offset += 2; // puntero al nombre
        offset += 2; // tipo
        offset += 2; // clase
        offset += 4; // ttl

        int rdLength = (buffer[offset] << 8) | buffer[offset + 1];
        offset += 2;

        if (rdLength < 1 || offset >= buffer.Length)
            return null;

        int names = buffer[offset];
        offset += 1;

        for (int i = 0; i < names; i++)
        {
            int entry = offset + i * 18;
            if (entry + 18 > buffer.Length)
                break;

            byte suffix = buffer[entry + 15];
            if (suffix is not (0x00 or 0x20))
                continue;

            string name = Encoding.ASCII.GetString(buffer, entry, 15).Trim(' ', '\0');
            if (name.Length > 0)
                return name;
        }

        return null;
    }
}
