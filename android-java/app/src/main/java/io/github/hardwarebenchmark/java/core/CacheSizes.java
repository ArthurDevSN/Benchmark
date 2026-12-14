package io.github.hardwarebenchmark.java.core;

/** CPU cache sizes in bytes, or null where the system does not report them. */
public final class CacheSizes {
    public static final CacheSizes UNKNOWN = new CacheSizes(null, null, null);

    public final Long l1DataBytes;
    public final Long l2Bytes;
    public final Long l3Bytes;

    public CacheSizes(Long l1DataBytes, Long l2Bytes, Long l3Bytes) {
        this.l1DataBytes = l1DataBytes;
        this.l2Bytes = l2Bytes;
        this.l3Bytes = l3Bytes;
    }

    public Long lastLevelBytes() {
        if (l3Bytes != null) {
            return l3Bytes;
        }
        return l2Bytes != null ? l2Bytes : l1DataBytes;
    }
}
