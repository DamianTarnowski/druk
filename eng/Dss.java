import eu.europa.esig.dss.jaxb.object.Message;
import eu.europa.esig.dss.model.FileDocument;
import eu.europa.esig.dss.pades.validation.PDFDocumentValidator;
import eu.europa.esig.dss.spi.DSSUtils;
import eu.europa.esig.dss.spi.validation.CommonCertificateVerifier;
import eu.europa.esig.dss.spi.x509.CommonTrustedCertificateSource;
import eu.europa.esig.dss.spi.x509.revocation.crl.ExternalResourcesCRLSource;
import java.io.File;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.List;

/**
 * Asks the DSS of the European Commission about signed files, for judge.py: java -cp jars Dss.java folder listing. The folder has root.pem and the lists of
 * revoked certificates, the listing a file and its password in every line. Says for every signature its level, whether it holds, what is wrong with it, and
 * what was added after it that should not have been.
 */
public class Dss {
    public static void main(String[] args) throws Exception {
        var folder = args[0];
        var trusted = new CommonTrustedCertificateSource();
        trusted.addCertificate(DSSUtils.loadCertificate(new File(folder, "root.pem")));
        for (var line : Files.readAllLines(Path.of(args[1]))) {
            var parts = line.split("\t", 2);
            var verifier = new CommonCertificateVerifier();
            verifier.setTrustedCertSources(trusted);
            verifier.setCrlSource(new ExternalResourcesCRLSource(new FileDocument(new File(folder, "root.crl")), new FileDocument(new File(folder, "issuer.crl"))));
            var validator = new PDFDocumentValidator(new FileDocument(parts[0]));
            if (!parts[1].isEmpty()) validator.setPasswordProtection(parts[1].toCharArray());
            validator.setCertificateVerifier(verifier);
            var reports = validator.validateDocument();
            var simple = reports.getSimpleReport();
            for (var id : simple.getSignatureIdList()) {
                var one = reports.getDiagnosticData().getSignatureById(id);
                System.out.println(String.join("\t", parts[0], simple.getSignatureFormat(id).toString(), simple.getIndication(id) + (simple.getSubIndication(id) == null ? "" : " " + simple.getSubIndication(id)),
                    said(simple.getAdESValidationErrors(id)) + one.getStructuralValidationMessages(), one.getPdfUndefinedChanges().stream().map(change -> change.getAction() + " " + change.getValue()).toList().toString()));
            }
        }
    }

    private static String said(List<Message> messages) {
        return messages.stream().map(message -> message.getValue()).toList().toString();
    }
}
