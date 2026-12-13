package com.glasslink.app.net

import android.media.MediaCodec
import android.media.MediaFormat
import android.view.Surface
import java.nio.ByteBuffer

class H264Player(
    private val surface: Surface,
    private val width: Int,
    private val height: Int,
    private val onFirstFrame: () -> Unit
) {
    private var codec: MediaCodec? = null
    private var configured = false
    private var firstFrame = false

    fun feed(data: ByteArray, ptsUs: Long, keyFrame: Boolean) {
        if (!configured) {
            if (!keyFrame) return
            val csd = AnnexB.extractCsd(data) ?: return
            configure(csd)
            configured = true
        }

        val codec = codec ?: return
        try {
            val inputIndex = codec.dequeueInputBuffer(10_000)
            if (inputIndex >= 0) {
                val buffer: ByteBuffer? = codec.getInputBuffer(inputIndex)
                if (buffer != null) {
                    buffer.clear()
                    buffer.put(data)
                    codec.queueInputBuffer(inputIndex, 0, data.size, ptsUs, 0)
                }
            }
            drain(codec)
        } catch (_: IllegalStateException) {
        }
    }

    private fun configure(csd: AnnexB.Csd) {
        val format = MediaFormat.createVideoFormat(MediaFormat.MIMETYPE_VIDEO_AVC, width, height)
        format.setByteBuffer("csd-0", ByteBuffer.wrap(csd.sps))
        format.setByteBuffer("csd-1", ByteBuffer.wrap(csd.pps))
        format.setInteger(MediaFormat.KEY_LOW_LATENCY, 1)
        format.setInteger(MediaFormat.KEY_PRIORITY, 0)

        val created = MediaCodec.createDecoderByType(MediaFormat.MIMETYPE_VIDEO_AVC)
        created.configure(format, surface, null, 0)
        created.start()
        codec = created
    }

    private fun drain(codec: MediaCodec) {
        val info = MediaCodec.BufferInfo()
        while (true) {
            val outputIndex = codec.dequeueOutputBuffer(info, 0)
            if (outputIndex >= 0) {
                codec.releaseOutputBuffer(outputIndex, true)
                if (!firstFrame) {
                    firstFrame = true
                    onFirstFrame()
                }
            } else if (outputIndex == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                continue
            } else {
                break
            }
        }
    }

    fun release() {
        try {
            codec?.stop()
        } catch (_: Throwable) {
        }
        try {
            codec?.release()
        } catch (_: Throwable) {
        }
        codec = null
    }
}
