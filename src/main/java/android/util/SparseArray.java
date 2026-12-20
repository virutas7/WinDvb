package android.util;

import java.util.TreeMap;

public class SparseArray<E> {
    private final TreeMap<Integer, E> map = new TreeMap<>();

    public SparseArray() {}
    public SparseArray(int initialCapacity) {}

    public void put(int key, E value) { map.put(key, value); }
    public E get(int key) { return map.get(key); }
    public E get(int key, E defaultValue) { return map.getOrDefault(key, defaultValue); }
    public void remove(int key) { map.remove(key); }
    public void delete(int key) { map.remove(key); }
    public int size() { return map.size(); }
    public void clear() { map.clear(); }
}
