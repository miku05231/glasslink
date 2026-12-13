package com.glasslink.app.net

import java.io.DataInputStream
import java.io.OutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder

data class PacketHeader(
    val type: Int,
    val flags: Int,
    val length: Int,
    val ptsUs: Long,
    val width: Int,
    val height: Int,
    val fps: Int,
    val rotation: Int
) {
    val isKeyFrame: Boolean get() = flags and 1 != 0
}

object Proto {
    const val HEADER_SIZE = 36
    private val magic = byteArrayOf('G'.code.toByte(), 'L'.code.toByte(), 'S'.code.toByte(), '1'.code.toByte())

    fun readPacket(input: DataInputStream): Pair<PacketHeader, ByteArray> {
        val headerBytes = ByteArray(HEADER_SIZE)
        input.readFully(headerBytes)
        for (i in 0 until 4) {
            if (headerBytes[i] != magic[i]) {
                throw IllegalStateException("bad packet magic")
            }
        }

        val buffer = ByteBuffer.wrap(headerBytes).order(ByteOrder.LITTLE_ENDIAN)
        val header = PacketHeader(
            type = headerBytes[4].toInt() and 0xFF,
            flags = headerBytes[5].toInt() and 0xFF,
            length = buffer.getInt(8),
            ptsUs = buffer.getLong(12),
            width = buffer.getInt(20),
            height = buffer.getInt(24),
            fps = buffer.getShort(28).toInt() and 0xFFFF,
            rotation = buffer.getShort(30).toInt() and 0xFFFF
        )

        if (header.length < 0 || header.length > 32 * 1024 * 1024) {
            throw IllegalStateException("bad packet length")
        }

        val payload = ByteArray(header.length)
        if (header.length > 0) {
            input.readFully(payload)
        }

        return header to payload
    }

    fun writePacket(
        output: OutputStream,
        type: Int,
        flags: Int,
        ptsUs: Long,
        width: Int,
        height: Int,
        fps: Int,
        rotation: Int,
        payload: ByteArray,
        lock: Any
    ) {
        val header = ByteArray(HEADER_SIZE)
        val buffer = ByteBuffer.wrap(header).order(ByteOrder.LITTLE_ENDIAN)
        header[0] = magic[0]
        header[1] = magic[1]
        header[2] = magic[2]
        header[3] = magic[3]
        header[4] = type.toByte()
        header[5] = flags.toByte()
        buffer.putInt(8, payload.size)
        buffer.putLong(12, ptsUs)
        buffer.putInt(20, width)
        buffer.putInt(24, height)
        buffer.putShort(28, fps.toShort())
        buffer.putShort(30, rotation.toShort())
        synchronized(lock) {
            output.write(header)
            output.write(payload)
            output.flush()
        }
    }

    fun writeControl(output: OutputStream, json: String, lock: Any) {
        val payload = json.toByteArray(Charsets.UTF_8)
        val header = ByteArray(HEADER_SIZE)
        val buffer = ByteBuffer.wrap(header).order(ByteOrder.LITTLE_ENDIAN)
        header[0] = magic[0]
        header[1] = magic[1]
        header[2] = magic[2]
        header[3] = magic[3]
        header[4] = 2
        header[5] = 0
        buffer.putInt(8, payload.size)
        buffer.putLong(12, 0)
        buffer.putInt(20, 0)
        buffer.putInt(24, 0)
        buffer.putShort(28, 0)
        buffer.putShort(30, 0)
        synchronized(lock) {
            output.write(header)
            output.write(payload)
            output.flush()
        }
    }
}

object AnnexB {
    data class Csd(val sps: ByteArray, val pps: ByteArray)

    fun split(data: ByteArray): List<ByteArray> {
        val units = ArrayList<ByteArray>(8)
        var i = 0
        while (i + 3 < data.size) {
            if (data[i] == 0.toByte() && data[i + 1] == 0.toByte()) {
                if (data[i + 2] == 1.toByte()) {
                    val start = i + 3
                    val next = findStart(data, start)
                    if (next > start) {
                        units.add(data.copyOfRange(start, next))
                    }
                    i = if (next > i) next else start
                } else if (data[i + 2] == 0.toByte() && i + 4 < data.size && data[i + 3] == 1.toByte()) {
                    val start = i + 4
                    val next = findStart(data, start)
                    if (next > start) {
                        units.add(data.copyOfRange(start, next))
                    }
                    i = if (next > i) next else start
                } else {
                    i++
                }
            } else {
                i++
            }
        }
        return units
    }

    fun extractCsd(data: ByteArray): Csd? {
        var sps: ByteArray? = null
        var pps: ByteArray? = null
        for (unit in split(data)) {
            if (unit.isEmpty()) continue
            when (unit[0].toInt() and 0x1F) {
                7 -> if (sps == null) sps = unit
                8 -> if (pps == null) pps = unit
            }
        }
        val s = sps ?: return null
        val p = pps ?: return null
        return Csd(s, p)
    }

    private fun findStart(data: ByteArray, from: Int): Int {
        var i = from
        while (i + 3 < data.size) {
            if (data[i] == 0.toByte() && data[i + 1] == 0.toByte() &&
                (data[i + 2] == 1.toByte() || (data[i + 2] == 0.toByte() && data[i + 3] == 1.toByte()))
            ) {
                return i
            }
            i++
        }
        return data.size
    }
}
