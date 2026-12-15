package io.github.hardwarebenchmark.java.desktop.platform;

import java.io.ByteArrayInputStream;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Base64;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import javax.xml.XMLConstants;
import javax.xml.parsers.DocumentBuilder;
import javax.xml.parsers.DocumentBuilderFactory;
import org.w3c.dom.Element;
import org.w3c.dom.Node;

/**
 * XML property lists as macOS tools print them (diskutil -plist, ioreg -a): dict as Map, array as List, string,
 * integer as Long (unsigned 64-bit values wrap to negative, as two's complement), real as Double, true / false,
 * data as byte[]. The parser loads no external entity or DTD.
 */
public final class Plist {
    private Plist() {
    }

    /** The root object, or null when the text is not a property list. */
    public static Object parse(String xml) {
        if (xml == null || xml.trim().isEmpty()) {
            return null;
        }
        try {
            DocumentBuilderFactory factory = DocumentBuilderFactory.newInstance();
            factory.setFeature(XMLConstants.FEATURE_SECURE_PROCESSING, true);
            factory.setFeature("http://apache.org/xml/features/nonvalidating/load-external-dtd", false);
            factory.setFeature("http://xml.org/sax/features/external-general-entities", false);
            factory.setFeature("http://xml.org/sax/features/external-parameter-entities", false);
            factory.setExpandEntityReferences(false);
            DocumentBuilder builder = factory.newDocumentBuilder();
            builder.setEntityResolver((publicId, systemId) -> new org.xml.sax.InputSource(new java.io.StringReader("")));
            Element root = builder.parse(new ByteArrayInputStream(xml.getBytes(StandardCharsets.UTF_8))).getDocumentElement();
            Element first = firstElement(root);
            return first == null ? null : value(first);
        } catch (Exception e) {
            return null;
        }
    }

    private static Object value(Element element) {
        switch (element.getTagName()) {
            case "dict": {
                Map<String, Object> map = new LinkedHashMap<>();
                String key = null;
                for (Node node = element.getFirstChild(); node != null; node = node.getNextSibling()) {
                    if (!(node instanceof Element)) {
                        continue;
                    }
                    Element child = (Element) node;
                    if (child.getTagName().equals("key")) {
                        key = child.getTextContent();
                    } else if (key != null) {
                        map.put(key, value(child));
                        key = null;
                    }
                }
                return map;
            }
            case "array": {
                List<Object> list = new ArrayList<>();
                for (Node node = element.getFirstChild(); node != null; node = node.getNextSibling()) {
                    if (node instanceof Element) {
                        list.add(value((Element) node));
                    }
                }
                return list;
            }
            case "string":
                return element.getTextContent();
            case "integer":
                try {
                    return new java.math.BigInteger(element.getTextContent().trim()).longValue();
                } catch (NumberFormatException e) {
                    return null;
                }
            case "real":
                try {
                    return Double.parseDouble(element.getTextContent().trim());
                } catch (NumberFormatException e) {
                    return null;
                }
            case "true":
                return Boolean.TRUE;
            case "false":
                return Boolean.FALSE;
            case "data":
                try {
                    return Base64.getMimeDecoder().decode(element.getTextContent().trim());
                } catch (IllegalArgumentException e) {
                    return null;
                }
            default:
                return element.getTextContent();
        }
    }

    private static Element firstElement(Element parent) {
        for (Node node = parent.getFirstChild(); node != null; node = node.getNextSibling()) {
            if (node instanceof Element) {
                return (Element) node;
            }
        }
        return null;
    }

    // ---------------------------------------------------------------- reading

    @SuppressWarnings("unchecked")
    public static Map<String, Object> dict(Object value) {
        return value instanceof Map ? (Map<String, Object>) value : new LinkedHashMap<>();
    }

    @SuppressWarnings("unchecked")
    public static List<Object> array(Object value) {
        return value instanceof List ? (List<Object>) value : new ArrayList<>();
    }

    /** A string value; data values are decoded as text (NUL-terminated, as IOKit stores names). */
    public static String string(Map<String, Object> dict, String key) {
        Object value = dict.get(key);
        if (value instanceof String) {
            String text = ((String) value).trim();
            return text.isEmpty() ? null : text;
        }
        if (value instanceof byte[]) {
            String text = new String((byte[]) value, StandardCharsets.UTF_8);
            int end = text.indexOf('\0');
            text = (end >= 0 ? text.substring(0, end) : text).trim();
            return text.isEmpty() ? null : text;
        }
        return null;
    }

    public static Long number(Map<String, Object> dict, String key) {
        Object value = dict.get(key);
        if (value instanceof Long) {
            return (Long) value;
        }
        if (value instanceof Double) {
            return ((Double) value).longValue();
        }
        return null;
    }

    public static Boolean bool(Map<String, Object> dict, String key) {
        Object value = dict.get(key);
        return value instanceof Boolean ? (Boolean) value : null;
    }
}
